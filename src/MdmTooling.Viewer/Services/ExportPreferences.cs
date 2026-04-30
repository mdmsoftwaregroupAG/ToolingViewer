using System.IO;
using System.Text.Json;

namespace MdmTooling.Viewer.Services;

/// Persistierte User-Praeferenzen fuer GTC-Export. Aktuell nur das zuletzt
/// verwendete Ziel-Verzeichnis — dient dem SaveFileDialog als InitialDirectory
/// damit der User nicht jedes Mal durch den File-Tree navigieren muss.
///
/// Speicherort: <c>%LOCALAPPDATA%\MdmToolingViewer\export-prefs.json</c>
public static class ExportPreferences
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MdmToolingViewer",
        "export-prefs.json");

    private sealed record Prefs(string? LastExportDir);

    public static string? LoadLastExportDir()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var prefs = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(FilePath));
            return prefs?.LastExportDir;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveLastExportDir(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            var parent = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Prefs(dir)));
        }
        catch
        {
            // best-effort — Praeferenz-Persistenz blockiert Export nicht.
        }
    }
}
