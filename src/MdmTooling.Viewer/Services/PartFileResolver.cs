using System.IO;
using MdmTooling.Core.Util;

namespace MdmTooling.Viewer.Services;

/// Resolves a Manufact_ID to the actual .AsmBuild / .MdmPrt files on disk.
/// Convention:
///   "ASM 615.301;1"  →  Assemblies\ASM_615_301;1.AsmBuild
///   "615.301"        →  MdmPart\CAD_615_301.MdmPrt
///   "212910 50/5"    →  MdmPart\CAD_212910_50_5.MdmPrt
///
/// Stem-Sanitisierung ist zentralisiert in <see cref="FileNameSanitizer"/>:
/// MDM speichert Komponenten-IDs mit Spaces, Punkten, Slashes ("212910 50/5",
/// "1A6B/1") — das Filesystem braucht aber Underscores statt aller dieser
/// Zeichen. Ohne Sanitizer wuerde ein '/' den Pfad in ein Sub-Verzeichnis
/// abbiegen statt einen Filename zu bilden.
public class PartFileResolver
{
    private readonly AppPaths _paths;

    public PartFileResolver(AppPaths paths) => _paths = paths;

    // .AsmBuild- und .MdmPrt-Auflösung liegt geteilt in MdmTooling.Core.Util.MdmPartFiles
    // (genutzt von Viewer UND GTC-Build) — eine Quelle, keine Duplizierung.
    public string? FindAsmBuild(string manufactId)
        => MdmPartFiles.FindAsmBuild(_paths.AssembliesDir, manufactId);

    public string? FindMdmPrt(string componentId)
        => MdmPartFiles.FindMdmPrt(_paths.PartsDir, componentId);

    public string? FindStepFile(string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return null;
        var stem = FileNameSanitizer.Sanitize(componentId);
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
        var stem = FileNameSanitizer.Sanitize(componentId);
        var withPrefix = Path.Combine(_paths.DrawingDir, "CAD_" + stem + ".dxf");
        if (File.Exists(withPrefix)) return withPrefix;
        var withoutPrefix = Path.Combine(_paths.DrawingDir, stem + ".dxf");
        if (File.Exists(withoutPrefix)) return withoutPrefix;
        return null;
    }

    /// Komponenten-Bitmap aus <c>PictureDir</c>. Konvention:
    /// <c>BMP_&lt;sanitized-CompId&gt;.png</c> (z.B. CompId "1322.0480" →
    /// "BMP_1322_0480.png"). Liefert null wenn keine Datei existiert oder
    /// PictureDir nicht konfiguriert ist.
    public string? FindComponentBitmap(string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId)) return null;
        if (string.IsNullOrEmpty(_paths.PictureDir) || !Directory.Exists(_paths.PictureDir)) return null;
        var stem = FileNameSanitizer.Sanitize(componentId);
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
        {
            var path = Path.Combine(_paths.PictureDir, "BMP_" + stem + ext);
            if (File.Exists(path)) return path;
            var withoutPrefix = Path.Combine(_paths.PictureDir, stem + ext);
            if (File.Exists(withoutPrefix)) return withoutPrefix;
        }
        return null;
    }

    /// Finds a thumbnail image for an assembly.
    /// Convention: D:\MDM\MDM_Data\Tooling\Assemblies\ASM_<id>.png
    public string? FindAssemblyThumbnail(string manufactId)
    {
        if (string.IsNullOrWhiteSpace(manufactId)) return null;
        var stem = FileNameSanitizer.Sanitize(manufactId);
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
        {
            var path = Path.Combine(_paths.AssembliesDir, stem + ext);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
