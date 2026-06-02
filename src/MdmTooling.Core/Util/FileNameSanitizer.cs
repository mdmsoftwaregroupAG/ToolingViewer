namespace MdmTooling.Core.Util;

/// Konvertiert eine MDM-ID (Manufact_ID, Komponenten-Code, ...) in einen
/// filesystem-tauglichen Stem. MDM speichert IDs mit Zeichen die Windows-
/// Dateisysteme nicht zulassen oder die in Pfaden mehrdeutig sind:
///
///   Space  ' '   →  '_'   (Convention seit Erstversion)
///   Punkt  '.'   →  '_'   (sonst kollidiert mit Datei-Endung-Logik)
///   Slash  '/'   →  '_'   (waere sonst Pfad-Separator)
///   Backsl '\\'  →  '_'   (waere sonst Pfad-Separator)
///   Sonstige  Path.GetInvalidFileNameChars() → '_'
///
/// Beispiele (alle real aus der DB):
///   "ASM 615.301;1"     →  "ASM_615_301;1"
///   "212910 50/5"       →  "212910_50_5"
///   "1A6B/1"            →  "1A6B_1"
///   "P4841C-5R-E57 WSP45G" → "P4841C-5R-E57_WSP45G"
///
/// Bindestriche, Unterstriche, Semikolons und alphanumerische Zeichen
/// bleiben unveraendert — das Original-MDM-Programm folgt derselben
/// Konvention beim Anlegen der Dateien.
///
/// Liegt in MdmTooling.Core (statt im Viewer-Project), damit auch
/// MdmTooling.Gtc.DocumentResolver.ToFileNameStem dieselbe Sanitisierung
/// nutzen kann — sonst Mismatch zwischen Catalog-Builder-Pfaden und den
/// vom Viewer aufgeloesten Dateien.
public static class FileNameSanitizer
{
    private static readonly HashSet<char> _invalid = BuildInvalid();

    private static HashSet<char> BuildInvalid()
    {
        var set = new HashSet<char>
        {
            ' ', '.', '/', '\\',
        };
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            set.Add(c);
        return set;
    }

    public static string Sanitize(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        var trimmed = id.Trim();
        if (trimmed.Length == 0) return "";

        // Hot path: einmal scannen ob ueberhaupt ersetzt werden muss.
        // Bei fast allen IDs ohne Probleme-Zeichen sparen wir den char[]-Build.
        var needsReplace = false;
        foreach (var c in trimmed)
        {
            if (_invalid.Contains(c)) { needsReplace = true; break; }
        }
        if (!needsReplace) return trimmed;

        var buf = new char[trimmed.Length];
        for (var i = 0; i < trimmed.Length; i++)
            buf[i] = _invalid.Contains(trimmed[i]) ? '_' : trimmed[i];
        return new string(buf);
    }
}
