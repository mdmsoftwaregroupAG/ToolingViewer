using System.IO;

namespace MdmTooling.Core.Util;

/// Auflösung einer Manufact_ID/Component_ID auf die zugehörige .MdmPrt-Mesh-
/// bzw. .AsmBuild-Datei. Zentralisiert die Pfad-Konvention, damit Viewer
/// (<c>PartFileResolver</c>) und GTC-Build dieselbe Logik nutzen — keine
/// Duplizierung. Stem-Sanitisierung über <see cref="FileNameSanitizer"/>.
///
///   "615.301"     →  &lt;partsDir&gt;\CAD_615_301.MdmPrt  (Fallback ohne CAD_-Prefix)
///   "ASM 615.301;1" →  &lt;assembliesDir&gt;\ASM_615_301;1.AsmBuild
public static class MdmPartFiles
{
    /// Findet die .MdmPrt-Datei zu einer Komponenten-ID in <paramref name="partsDir"/>.
    /// Bevorzugt das "CAD_"-Prefix, fällt auf den bloßen Stem zurück. <c>null</c>,
    /// wenn keine Variante existiert.
    public static string? FindMdmPrt(string partsDir, string componentId)
    {
        if (string.IsNullOrWhiteSpace(componentId) || string.IsNullOrEmpty(partsDir)) return null;
        var stem = FileNameSanitizer.Sanitize(componentId);
        var withPrefix    = Path.Combine(partsDir, "CAD_" + stem + ".MdmPrt");
        var withoutPrefix = Path.Combine(partsDir, stem + ".MdmPrt");
        if (File.Exists(withPrefix))    return withPrefix;
        if (File.Exists(withoutPrefix)) return withoutPrefix;
        return null;
    }

    /// Findet die .AsmBuild-Datei zu einer Baugruppen-ID in <paramref name="assembliesDir"/>.
    public static string? FindAsmBuild(string assembliesDir, string manufactId)
    {
        if (string.IsNullOrWhiteSpace(manufactId) || string.IsNullOrEmpty(assembliesDir)) return null;
        var stem = FileNameSanitizer.Sanitize(manufactId);
        var candidate = Path.Combine(assembliesDir, stem + ".AsmBuild");
        return File.Exists(candidate) ? candidate : null;
    }
}
