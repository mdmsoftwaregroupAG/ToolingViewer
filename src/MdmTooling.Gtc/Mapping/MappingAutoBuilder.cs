using MdmTooling.Core.Models;
using MdmTooling.Data.Entities;

namespace MdmTooling.Gtc.Mapping;

/// Brief: scans every available DB row + its mesh bounding box and
/// figures out — purely by data correlation — which ValN slot
/// represents OAL, DC, etc., per ToolGroup.
/// The user can later override individual mappings.
public class MappingAutoBuilder
{
    public sealed record Sample(
        int? GroupId, int? SubGroup,
        string ManufactId,
        IReadOnlyList<float?> Vals,    // Vals[0]==Val1, Vals[24]==Val25
        BoundingBox? Bbox,
        string? Description,
        string? ClampMe,
        string? ClampNext);

    public sealed record AutoBuildReport(
        int GroupsProcessed,
        int GroupsWithOal,
        int GroupsWithDc,
        int GroupsWithAxis);

    /// Tolerance for "this Val matches this measured length" (relative).
    private const float MatchTolerance = 0.05f;   // 5%
    /// Absolute tolerance for tiny values (<1mm).
    private const float MatchAbs = 0.5f;

    public AutoBuildReport Build(
        PropertyMappingFile target,
        IEnumerable<Sample> samples,
        IEnumerable<ToolGroup> groups)
    {
        var byGroup = samples
            .Where(s => s.GroupId.HasValue && s.Bbox.HasValue && !s.Bbox.Value.IsEmpty)
            .GroupBy(s => $"{s.GroupId}:{s.SubGroup ?? 0}");

        var groupDescriptions = groups
            .Where(g => g.MGroup.HasValue)
            .ToDictionary(
                g => $"{g.MGroup}:{g.SGroup ?? 0}",
                g => (g.Description ?? g.DisplayName ?? "").Trim(),
                StringComparer.Ordinal);

        int processed = 0, withOal = 0, withDc = 0, withAxis = 0;

        foreach (var grp in byGroup)
        {
            processed++;
            var key = grp.Key;
            if (!target.Groups.TryGetValue(key, out var mapping))
            {
                mapping = new GroupMapping
                {
                    Description = groupDescriptions.TryGetValue(key, out var d) ? d : null,
                    AutoDetected = true,
                };
                target.Groups[key] = mapping;
            }

            // Detect tool axis: which dimension is consistently the longest?
            var axis = DetectAxis(grp);
            if (axis != null)
            {
                mapping.Axis = axis;
                withAxis++;
            }

            // Detect OAL: which Val slot most often equals the longest bbox dimension?
            var oalVal = DetectValMatching(grp, s => GetAxisLength(s.Bbox!.Value, mapping.Axis));
            if (oalVal != null && string.IsNullOrEmpty(mapping.OalVal))
            {
                mapping.OalVal = oalVal;
                withOal++;
                if (!mapping.ValueToProperty.ContainsKey(oalVal))
                    mapping.ValueToProperty[oalVal] = "OAL";
            }

            // Detect DC: which Val slot most often equals the cross-section diameter (bbox width across non-axis dims)?
            var dcVal = DetectValMatching(grp, s => GetCrossSectionDiameter(s.Bbox!.Value, mapping.Axis));
            if (dcVal != null && dcVal != mapping.OalVal && string.IsNullOrEmpty(mapping.DcVal))
            {
                mapping.DcVal = dcVal;
                withDc++;
                if (!mapping.ValueToProperty.ContainsKey(dcVal))
                    mapping.ValueToProperty[dcVal] = "DC";
            }

            // Default tool_type guess: assemblies (>= 1 child) -> "assembly" only at top-level;
            // here we are mapping per-group so default to "tool_item" / "adaptive_item" by clamping.
            if (string.IsNullOrEmpty(mapping.ToolType) || mapping.ToolType == "tool_item")
            {
                var hasMachineSide = grp.Any(s => !string.IsNullOrWhiteSpace(s.ClampMe)
                                                 && IsMachineSideCode(s.ClampMe!));
                if (hasMachineSide && grp.Any(s => !string.IsNullOrWhiteSpace(s.ClampNext)))
                    mapping.ToolType = "adaptive_item";
            }
        }

        return new AutoBuildReport(processed, withOal, withDc, withAxis);
    }

    /// Picks the Val slot whose values across all samples best match `targetExtractor`.
    /// Returns "Val1".."Val25" or null if no clear winner.
    private static string? DetectValMatching(IGrouping<string, Sample> grp, Func<Sample, float> targetExtractor)
    {
        var scores = new int[25];
        var samples = grp.ToList();
        foreach (var s in samples)
        {
            var target = targetExtractor(s);
            if (target <= 0.001f) continue;
            for (int slot = 0; slot < 25; slot++)
            {
                var v = s.Vals[slot];
                if (!v.HasValue || v.Value <= 0.001f) continue;
                if (Matches(v.Value, target)) scores[slot]++;
            }
        }

        // pick slot with highest score, but require a meaningful majority (>=50% of valid samples)
        int best = -1; int bestScore = 0;
        for (int slot = 0; slot < 25; slot++)
        {
            if (scores[slot] > bestScore) { bestScore = scores[slot]; best = slot; }
        }
        if (best < 0 || bestScore == 0) return null;
        if (bestScore < Math.Max(2, samples.Count / 2)) return null;
        return $"Val{best + 1}";
    }

    private static string? DetectAxis(IGrouping<string, Sample> grp)
    {
        int xWins = 0, yWins = 0, zWins = 0;
        foreach (var s in grp)
        {
            var bb = s.Bbox!.Value;
            if (bb.SizeX >= bb.SizeY && bb.SizeX >= bb.SizeZ) xWins++;
            else if (bb.SizeY >= bb.SizeZ) yWins++;
            else zWins++;
        }
        if (xWins >= yWins && xWins >= zWins) return "X";
        if (yWins >= zWins) return "Y";
        return "Z";
    }

    private static float GetAxisLength(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.SizeY,
        "Z" => bb.SizeZ,
        _   => bb.SizeX,
    };

    private static float GetCrossSectionDiameter(BoundingBox bb, string axis) => axis switch
    {
        "Y" => Math.Max(bb.SizeX, bb.SizeZ),
        "Z" => Math.Max(bb.SizeX, bb.SizeY),
        _   => Math.Max(bb.SizeY, bb.SizeZ),
    };

    private static bool Matches(float val, float target)
    {
        var diff = Math.Abs(val - target);
        if (diff <= MatchAbs) return true;
        return diff <= target * MatchTolerance;
    }

    private static bool IsMachineSideCode(string code)
    {
        var c = code.Trim().ToUpperInvariant();
        return c.StartsWith("HSK") || c.StartsWith("BT") || c.StartsWith("CAT")
            || c.StartsWith("CAPTO") || c.StartsWith("KM") || c.StartsWith("ABS");
    }
}
