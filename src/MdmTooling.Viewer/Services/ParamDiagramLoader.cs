using System.IO;
using System.Windows.Media;
using SharpVectors.Converters;
using SharpVectors.Renderers.Wpf;

namespace MdmTooling.Viewer.Services;

/// Laedt SVG-Bemassungsskizzen aus <c>Resources/ParamDiagrams/*.svg</c> als
/// WPF-<see cref="ImageSource"/>. Genutzt von der Filter-Sektion in der
/// Komponenten-Bibliothek — pro aktivem Tool-Typ wird eine Skizze angezeigt.
///
/// Caching: Pro Datei wird die <see cref="DrawingImage"/> EINMAL gerendert
/// und gefreezet. SharpVectors-Parsing ist nicht trivial, ein Re-Parse pro
/// Tab-Wechsel waere spuerbar — daher das In-Memory-Dict. Die
/// SVG-Inhalte aendern sich zur Laufzeit nicht (ship-bundled).
///
/// Defensive: Fehlende Dateien, korrupte SVGs, oder Parser-Exceptions
/// fuehren zu einem stillen <c>null</c>-Return — die UI versteckt das
/// Image dann automatisch.
public static class ParamDiagramLoader
{
    private static readonly object _lock = new();
    private static readonly Dictionary<string, ImageSource?> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Lazy<string> _baseDir = new(() =>
        Path.Combine(AppContext.BaseDirectory, "Resources", "ParamDiagrams"));

    private static readonly Lazy<WpfDrawingSettings> _settings = new(() =>
        new WpfDrawingSettings
        {
            // OptimizePath stuft Pfad-Operationen herunter wenn das SVG
            // sehr komplex ist — bei den Bemassungsskizzen unkritisch, aber
            // schadet auch nicht. EnsureViewboxSize verhindert unsichtbare
            // Inhalte wenn ein SVG ohne expliziter width/height kommt.
            IncludeRuntime  = false,
            TextAsGeometry  = false,
            OptimizePath    = true,
            EnsureViewboxSize = true,
        });

    /// Bekommt einen SVG-Dateinamen (z.B. <c>"EndMilParams.svg"</c>) und
    /// liefert ein <see cref="ImageSource"/>, das in <c>&lt;Image
    /// Source="..."/&gt;</c> gebunden werden kann. Gibt <c>null</c> zurueck
    /// wenn die Datei fehlt oder das SVG nicht parst.
    public static ImageSource? Load(string? svgFileName)
    {
        if (string.IsNullOrWhiteSpace(svgFileName)) return null;

        lock (_lock)
        {
            if (_cache.TryGetValue(svgFileName, out var cached)) return cached;

            ImageSource? result = null;
            try
            {
                var path = Path.Combine(_baseDir.Value, svgFileName);
                if (File.Exists(path))
                {
                    var reader  = new FileSvgReader(_settings.Value);
                    var drawing = reader.Read(path);
                    if (drawing is not null)
                    {
                        var image = new DrawingImage(drawing);
                        if (image.CanFreeze) image.Freeze();
                        result = image;
                    }
                }
            }
            catch
            {
                // Parse-/IO-Fehler werden geschluckt — die UI faellt auf
                // den "kein Diagramm"-Zustand zurueck. Diagnose ueber den
                // null-Return reicht; die SVGs sind dev-time gepflegt.
                result = null;
            }

            _cache[svgFileName] = result;
            return result;
        }
    }
}
