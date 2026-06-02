using MdmTooling.Core.Models;

namespace MdmTooling.Viewer.Services;

/// Logische Klassifikation eines Mesh-Bodies innerhalb eines
/// Werkzeug-/Halter-MdmPrt-Files. Geometrisch aus der Body-Bbox vs.
/// Doc-Bbox abgeleitet — MDM-Konvention: Tip rechts (MaxX), Schaft
/// links (MinX). Halter-Bauteile (tool_type "adaptive_item") bekommen
/// pauschal <see cref="Holder"/>, weil dort kein Schneid-/Schaft-Konzept
/// gilt. Wird im Body-Farb-Editor als Status-Zeile angezeigt
/// ("Schneide" / "Schaft" / ...).
public enum BodyKind
{
    Cutting,
    Shank,
    Holder,
    Other,
}

public static class BodyKindExtensions
{
    public static string DisplayName(this BodyKind k) => k switch
    {
        BodyKind.Cutting => "Schneide",
        BodyKind.Shank   => "Schaft",
        BodyKind.Holder  => "Halter",
        _                => "Andere",
    };

    /// Klassifikation pro Body. <paramref name="isHolder"/> kommt vom
    /// Caller (z.B. AssemblyDetailVm/ComponentDetailVm aus der
    /// Mapping-tool_type-Information). Wenn true → immer Holder.
    /// Sonst Schneide- vs Schaft-Heuristik:
    ///   - Schneide: Body-Bbox liegt im rechten 35% des Doc-Bbox-X-Bereichs
    ///   - Schaft:   Body-Bbox liegt im linken 25% des Doc-Bbox-X-Bereichs
    ///   - Other:    alles dazwischen (Mehrteil-Bauteile, Mittelstuecke)
    /// Mass: Body-Mittelpunkt-X gegen die Doc-Bbox-Spanne.
    public static BodyKind Classify(BoundingBox docBbox, BoundingBox bodyBbox, bool isHolder)
    {
        if (isHolder) return BodyKind.Holder;

        double docMin = docBbox.MinX;
        double docMax = docBbox.MaxX;
        double docLen = docMax - docMin;
        if (docLen < 1e-6) return BodyKind.Other;

        double bodyCenter = (bodyBbox.MinX + bodyBbox.MaxX) / 2.0;
        double frac = (bodyCenter - docMin) / docLen;   // 0 = links/Schaft, 1 = rechts/Tip

        if (frac >= 0.65) return BodyKind.Cutting;
        if (frac <= 0.25) return BodyKind.Shank;
        return BodyKind.Other;
    }
}
