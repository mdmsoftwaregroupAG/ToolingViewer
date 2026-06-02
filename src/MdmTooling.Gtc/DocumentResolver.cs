using MdmTooling.Gtc.Models;

namespace MdmTooling.Gtc;

/// Maps a Manufact_ID like "615.301" or "ASM 615.301;1" to the actual file
/// names referenced by the GTC catalog (.stp / .jpg / .dxf).
/// Files live under D:\MDM\MDM_Data\Tooling\{Step,MdmBitmaps,MdmDraw,Assemblies}
/// — paths are configured by the caller (appsettings.json / DI), not hard-coded.
public class DocumentResolver
{
    public string? StepDir       { get; init; }
    public string? PictureDir    { get; init; }
    public string? DrawingDir    { get; init; }
    public string? AssembliesDir { get; init; }

    /// `prefix` is "CAD_" for components, "" for assemblies (which already include "ASM " in the id).
    /// ALLE vier Documents-Felder werden IMMER emittiert (kanonische Dateinamen) — der GTC-
    /// Converter erwartet diese Struktur 1:1 wie im Beispiel-Catalog. Fehlende Source-Files
    /// werden vom Staging-Schritt einfach übersprungen, der Catalog selbst muss vollständig sein.
    public Documents? Resolve(string manufactId, string prefix, bool isAssembly = false)
    {
        var safe = ToFileNameStem(manufactId, prefix);
        if (string.IsNullOrEmpty(safe)) return null;

        return new Documents
        {
            Detailed3dModel = $"{safe}.stp",
            Basic3dModel    = $"{safe}.stp",
            Picture         = isAssembly ? $"{safe}.png" : $"{safe}.jpg",
            Drawing2d       = $"{safe}.dxf",
        };
    }

    /// Finds the actual source file on disk for a canonical document filename
    /// referenced by the catalog. Tries multiple stem (with/without "CAD_")
    /// and extension casings. Returns the source full path so the caller can
    /// copy it into the staging dir under the canonical name.
    public bool TryFindSource(string canonicalFileName, bool isAssembly, out string? sourcePath)
    {
        sourcePath = null;
        if (string.IsNullOrWhiteSpace(canonicalFileName)) return false;

        var ext = Path.GetExtension(canonicalFileName).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(canonicalFileName);

        var sourceDir = ext switch
        {
            ".stp" or ".step"           => StepDir,
            ".dxf"                      => DrawingDir,
            ".jpg" or ".jpeg" or ".png" => isAssembly ? AssembliesDir : PictureDir,
            _                           => null,
        };
        if (string.IsNullOrEmpty(sourceDir)) return false;

        var stems = new List<string> { stem };
        if (stem.StartsWith("CAD_", StringComparison.OrdinalIgnoreCase))
            stems.Add(stem.Substring(4));
        else if (!stem.StartsWith("ASM_", StringComparison.OrdinalIgnoreCase))
            stems.Add("CAD_" + stem);

        // Bauteil-Bilder können in MdmBitmaps mit "BMP_"-Prefix vorliegen.
        if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
        {
            string baseStem = stem.StartsWith("CAD_", StringComparison.OrdinalIgnoreCase) ? stem.Substring(4) : stem;
            if (!baseStem.StartsWith("ASM_", StringComparison.OrdinalIgnoreCase))
                stems.Add("BMP_" + baseStem);
        }

        string[] exts = ext switch
        {
            ".stp" or ".step"           => new[] { ".step", ".stp", ".STEP", ".STP" },
            ".jpg" or ".jpeg"           => new[] { ".jpg", ".jpeg", ".JPG", ".JPEG" },
            ".png"                      => new[] { ".png", ".PNG" },
            ".dxf"                      => new[] { ".dxf", ".DXF" },
            _                           => new[] { ext },
        };

        foreach (var s in stems)
        foreach (var e in exts)
        {
            var path = Path.Combine(sourceDir, s + e);
            if (File.Exists(path)) { sourcePath = path; return true; }
        }
        return false;
    }

    /// "ASM 615.301;1"   → "ASM_615_301;1"
    /// "615.301"         → "CAD_615_301"
    /// "112.125"         → "CAD_112_125"
    /// "212910 50/5"     → "CAD_212910_50_5"
    public static string ToFileNameStem(string manufactId, string prefix)
    {
        if (string.IsNullOrWhiteSpace(manufactId)) return "";
        var s = MdmTooling.Core.Util.FileNameSanitizer.Sanitize(manufactId);
        if (s.StartsWith("ASM_", StringComparison.OrdinalIgnoreCase))
            return s; // assemblies already carry their own prefix
        return prefix + s;
    }

    public bool FileExists(string fileName)
    {
        return TryResolve(fileName, out _);
    }

    public bool TryResolve(string fileName, out string? fullPath)
    {
        fullPath = null;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var dir = ext switch
        {
            ".stp" or ".step"          => StepDir,
            ".jpg" or ".jpeg" or ".png" => PictureDir,
            ".dxf"                      => DrawingDir,
            _                           => null,
        };
        if (string.IsNullOrEmpty(dir)) return false;
        var candidate = Path.Combine(dir, fileName);
        if (File.Exists(candidate)) { fullPath = candidate; return true; }
        return false;
    }
}
