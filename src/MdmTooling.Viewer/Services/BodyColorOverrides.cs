using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace MdmTooling.Viewer.Services;

/// Persistente Body-Farb-Overrides als flache JSON-Datei. Format:
/// <code>{ "{compId}::{bodyName-or-#index}": "#RRGGBB", ... }</code>
/// Wird vom <see cref="Views.BodyColorEditorWindow"/> beim OK gefuellt
/// und beim <c>BuildBodiesVisual</c>-Path nach der MdmPrt-Default-Farbe
/// gequert. Synthetic-Copy-Suffixe ("CompId~2" fuer Wendeplatten-Kopie 2)
/// werden im Schluessel gestrippt — alle Kopien einer Wendeplatte teilen
/// damit denselben Override.
///
/// Thread-Safety: alle Get/Set/Remove-Aufrufe sind durch einen Lock
/// serialisiert; Save schreibt synchron in den File-System-Pfad. Bei
/// Schreib-Fehlern (Read-Only-Share, gesperrt) wird der Fehler
/// geschluckt — Saving ist best-effort, ein Crash beim Save waere fuer
/// den User schlimmer als ein verlorener Override.
public static class BodyColorOverrides
{
    private static string? _path;
    private static Dictionary<string, string>? _cache;
    private static readonly object _lock = new();

    /// Einmal beim App-Start aus dem MainVm aufgerufen. Bevor Initialize
    /// gerufen wird sind Get/Set no-ops (returns null / silent skip),
    /// damit Tests / Pre-Setup-Pfade nicht crashen.
    public static void Initialize(string path)
    {
        lock (_lock)
        {
            _path = path;
            _cache = null; // Re-load lazy beim naechsten Get/Set
        }
    }

    /// Schluessel-Format: "{compId-ohne-~Suffix}::{bodyName-oder-#index}".
    /// Index-Fallback fuer Bodies ohne Name (oder fuer Mesh-Fallback ohne
    /// BodyData). Trim() auf compId weil DB-Strings oft padded sind.
    public static string MakeKey(string compId, string bodyName, int bodyIndex)
    {
        var src = compId ?? "";
        var idx = src.IndexOf('~');
        var baseId = idx > 0 ? src.Substring(0, idx) : src;
        var name = string.IsNullOrEmpty(bodyName) ? $"#{bodyIndex}" : bodyName;
        return $"{baseId.Trim()}::{name}";
    }

    public static Color? Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var dict = LoadIfNeeded();
        if (!dict.TryGetValue(key, out var hex)) return null;
        return TryParseHex(hex);
    }

    public static void Set(string key, Color color)
    {
        if (string.IsNullOrEmpty(key)) return;
        var dict = LoadIfNeeded();
        dict[key] = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        SaveCache();
    }

    public static void Remove(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var dict = LoadIfNeeded();
        if (dict.Remove(key)) SaveCache();
    }

    private static Dictionary<string, string> LoadIfNeeded()
    {
        lock (_lock)
        {
            if (_cache != null) return _cache;
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
                return _cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var json = File.ReadAllText(_path);
                var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                _cache = raw is null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(raw, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                _cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            return _cache;
        }
    }

    private static void SaveCache()
    {
        lock (_lock)
        {
            if (string.IsNullOrEmpty(_path) || _cache is null) return;
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(_cache,
                    new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_path, json);
            }
            catch
            {
                // Best-effort. Ein verlorener Override ist weniger schlimm
                // als ein Crash mitten im Color-Editor-OK.
            }
        }
    }

    private static Color? TryParseHex(string hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        var t = hex.Trim().TrimStart('#');
        if (t.Length != 6) return null;
        if (!byte.TryParse(t.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)) return null;
        if (!byte.TryParse(t.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)) return null;
        if (!byte.TryParse(t.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) return null;
        return Color.FromRgb(r, g, b);
    }
}
