using System.Windows.Media.Imaging;

namespace MdmTooling.Viewer.Rendering;

/// Off-screen-Renderer fuer 3D-Mesh-Thumbnails.
///
/// Implementierungen sind WPF-Thread-affin (UI-Thread) und liefern eine
/// frozen <see cref="BitmapSource"/> oder null bei Fehler / leerem Mesh.
/// Konsumenten haengen optional einen Decorator wie ein Cache (PNG-LRU)
/// davor — die Renderer selbst sind stateless ausser dem internen
/// Mesh-Reader.
public interface IThumbnailRenderer
{
    BitmapSource? Render(string meshPath, ThumbnailRenderOptions options);
}
