using System.IO;
using System.Text.Json;

namespace MdmTooling.Viewer.Services;

/// Persistiert kleine UI-State-Werte (aktiver Tab, Splitter-Position, ...)
/// zwischen App-Sessions. JSON in
/// <c>%LOCALAPPDATA%\MdmToolingViewer\ui-state.json</c>. Best-effort —
/// Lese-/Schreibfehler werden geschluckt, der Default ist immer brauchbar.
///
/// Nicht zu verwechseln mit <see cref="MdmTooling.Viewer.Behaviors.WindowStatePersistence"/>
/// (Window-Position/-Groesse) — UiState ist fuer App-interne View-States,
/// die kein Window-Behavior brauchen.
public static class UiStateStore
{
    private static readonly Lazy<string> _path = new(() =>
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MdmToolingViewer");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "ui-state.json");
    });

    private static UiState? _cache;

    public static UiState Load()
    {
        if (_cache is not null) return _cache;
        try
        {
            if (File.Exists(_path.Value))
            {
                var json = File.ReadAllText(_path.Value);
                _cache = JsonSerializer.Deserialize<UiState>(json) ?? new UiState();
            }
            else
            {
                _cache = new UiState();
            }
        }
        catch
        {
            _cache = new UiState();
        }
        return _cache;
    }

    public static void Save(UiState state)
    {
        _cache = state;
        try
        {
            File.WriteAllText(_path.Value, JsonSerializer.Serialize(state));
        }
        catch { /* persistenz ist best-effort */ }
    }
}

/// Persistierter UI-State. Neue Felder hier ergaenzen — JsonSerializer
/// faellt bei fehlenden Feldern auf Default-Werte zurueck (forward-kompatibel).
public sealed class UiState
{
    /// Aktiver Tab im Komponenten-Bibliothek-Detail-TabControl.
    /// 0=Eigenschaften, 1=Verwendung, 2=Historie, 3=NC-Listen.
    public int ComponentInfoTabIndex { get; set; }
}
