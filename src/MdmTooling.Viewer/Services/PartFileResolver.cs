using System.IO;

namespace MdmTooling.Viewer.Services;

/// Resolves a Manufact_ID to the actual .AsmBuild / .MdmPrt files on disk.
/// Convention:
///   "ASM 615.301;1"  →  Assemblies\ASM_615_301;1.AsmBuild
///   "615.301"        →  MdmPart\CAD_615_301.MdmPrt
///   "655.388"        →  MdmPart\CAD_655_388.MdmPrt
public class PartFileResolver
{
    private readonly AppPaths _paths;

    public PartFileResolver(AppPaths paths) => _paths = paths;

    public string? FindAsmBuild(string manufactId)
    {
        if (string.IsNullOrWhiteSpace(manufactId)) return null;
        var stem = manufactId.Trim().Replace(' ', '_').Replace('.', '_');
        var candidate = Path.Combine(_paths.AssembliesDir, stem + ".AsmBuild");
        return File.Exists(candidate) ? candidate : null;
    }

    public string? FindMdmPrt(string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return null;
        var stem = componentId.Trim().Replace(' ', '_').Replace('.', '_');
        var withPrefix    = Path.Combine(_paths.PartsDir, "CAD_" + stem + ".MdmPrt");
        var withoutPrefix = Path.Combine(_paths.PartsDir, stem + ".MdmPrt");
        if (File.Exists(withPrefix))    return withPrefix;
        if (File.Exists(withoutPrefix)) return withoutPrefix;
        return null;
    }

    public string? FindStepFile(string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return null;
        var stem = componentId.Trim().Replace(' ', '_').Replace('.', '_');
        foreach (var ext in new[] { ".step", ".stp", ".STEP", ".STP" })
        {
            var path = Path.Combine(_paths.StepDir, "CAD_" + stem + ext);
            if (File.Exists(path)) return path;
            var alt = Path.Combine(_paths.StepDir, stem + ext);
            if (File.Exists(alt)) return alt;
        }
        return null;
    }

    /// 2D-Zeichnung als DXF — Konvention: <DrawingDir>\CAD_<id>.dxf
    public string? FindDxf(string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return null;
        if (string.IsNullOrEmpty(_paths.DrawingDir) || !Directory.Exists(_paths.DrawingDir)) return null;
        var stem = componentId.Trim().Replace(' ', '_').Replace('.', '_');
        var withPrefix = Path.Combine(_paths.DrawingDir, "CAD_" + stem + ".dxf");
        if (File.Exists(withPrefix)) return withPrefix;
        var withoutPrefix = Path.Combine(_paths.DrawingDir, stem + ".dxf");
        if (File.Exists(withoutPrefix)) return withoutPrefix;
        return null;
    }

    /// Finds a thumbnail image for an assembly.
    /// Convention: D:\MDM\MDM_Data\Tooling\Assemblies\ASM_<id>.png
    public string? FindAssemblyThumbnail(string manufactId)
    {
        if (string.IsNullOrWhiteSpace(manufactId)) return null;
        var stem = manufactId.Trim().Replace(' ', '_').Replace('.', '_');
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
        {
            var path = Path.Combine(_paths.AssembliesDir, stem + ext);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
