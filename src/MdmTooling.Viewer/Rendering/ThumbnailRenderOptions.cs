using System.Windows.Media;

namespace MdmTooling.Viewer.Rendering;

/// Render-Konfiguration fuer einen einzelnen Thumbnail-Aufruf.
///
/// <param name="Width">Pixel-Breite des erzeugten Bitmaps.</param>
/// <param name="Height">Pixel-Hoehe des erzeugten Bitmaps.</param>
/// <param name="Background">Hintergrund-Farbe; <c>null</c> = transparent.</param>
/// <param name="View">Standard-CAD-Ansicht (Iso, Top, Front, ...).</param>
/// <param name="Dpi">DPI fuer <see cref="System.Windows.Media.Imaging.RenderTargetBitmap"/>.
/// Default 192 (≈ 2x Supersampling) — RenderTargetBitmap hat kein MSAA, hoehere
/// Pixeldichte plus CSS-/Image-Downscaling im Konsumenten ergibt saubere Edges.</param>
/// <param name="CompId">Komponenten-ID — wird fuer das Body-Color-Override-Lookup
/// (siehe <c>BodyColorOverrides</c>) sowie fuer den Hash der Fallback-Farbe
/// (<c>Visual3DHelpers.ColorForId</c>) genutzt. Optional.</param>
/// <param name="FieldOfViewDeg">Horizontale FoV in Grad. Default 35° matcht
/// den Live-Viewer-Look.</param>
/// <param name="Margin">Multiplikator auf die max-Dimension des Bauteils
/// fuer die Camera-Distanz. Default 2.2 — empirisch erprobt: liefert bei
/// langen Bauteilen genug Diagonal-Polster, bei kurzen entsteht etwas mehr
/// Whitespace — beides visuell akzeptabel und immun gegen Edge-Offsets
/// oder Pixel-Bounds (BillboardText / ScreenSpaceLines).</param>
public sealed record ThumbnailRenderOptions(
    int Width = 1200,
    int Height = 900,
    Color? Background = null,
    RenderViewType View = RenderViewType.Iso,
    double Dpi = 192,
    string? CompId = null,
    double FieldOfViewDeg = 35.0,
    double Margin = 2.2);
