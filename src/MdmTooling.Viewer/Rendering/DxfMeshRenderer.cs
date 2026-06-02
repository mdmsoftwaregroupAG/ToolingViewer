using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.Rendering;

/// Off-screen-Renderer fuer 2D-DXF-Drawings als PNG. Pendant zum
/// <see cref="ComponentMeshRenderer"/>: nutzt denselben <see cref="IThumbnailRenderer"/>-
/// Contract, frisst aber DXF-Pfade statt PRT-Pfade. Liefert eine
/// orthografische Top-Down-Ansicht der DXF-Linien — passend zum
/// Datenblatt neben dem 3D-Render.
///
/// Architektur: parst via <see cref="DxfRenderer.Parse"/>, baut den
/// LinesVisual3D-Subtree via <see cref="DxfRenderer.BuildVisual"/>,
/// haengt ihn in ein Off-screen <see cref="Viewport3D"/> mit
/// <see cref="OrthographicCamera"/> — Orthographic statt Perspective,
/// damit DXF-Linien nicht perspektivisch verzerrt werden.
public sealed class DxfMeshRenderer : IThumbnailRenderer
{
    public BitmapSource? Render(string dxfPath, ThumbnailRenderOptions options)
    {
        if (string.IsNullOrWhiteSpace(dxfPath) || !File.Exists(dxfPath))
            return null;

        try
        {
            var data = DxfRenderer.Parse(dxfPath);
            // Alle Layer sichtbar — der Datenblatt-Konsument kann nicht
            // wie der Live-Viewer Layer toggeln, also zeigen wir alles.
            var visible = new HashSet<string>(data.Layers, StringComparer.OrdinalIgnoreCase);
            var dxfVisual = DxfRenderer.BuildVisual(data, visible);
            if (dxfVisual is null) return null;

            var sceneRoot = new ModelVisual3D();
            sceneRoot.Children.Add(dxfVisual);

            // Bounds aus dem gebauten Lines-Subtree — DXF liegt typisch
            // in der XY-Welt-Ebene (Z=0), das Framing nutzt sx/sy.
            var bounds = Rect3D.Empty;
            try
            {
                var b = Visual3DHelper.FindBounds(sceneRoot, Transform3D.Identity);
                if (!b.IsEmpty) bounds = b;
            }
            catch { }
            if (bounds.IsEmpty) return null;

            double sx = Math.Max(bounds.SizeX, 1.0);
            double sy = Math.Max(bounds.SizeY, 1.0);
            var center = new Point3D(
                bounds.X + sx * 0.5,
                bounds.Y + sy * 0.5,
                bounds.Z + bounds.SizeZ * 0.5);

            // Orthographic Camera: Width = groessere Achse * margin,
            // Aspect-Korrektur durch Bitmap-Aspect (Helix passt automatisch).
            // Position weit genug auf +Z damit FarPlane > Mesh-Z liegt.
            double aspect = (double)options.Width / options.Height;
            double width  = Math.Max(sx, sy * aspect) * options.Margin;

            var camera = new OrthographicCamera
            {
                Position           = new Point3D(center.X, center.Y, center.Z + Math.Max(bounds.SizeZ, 1) * 5 + 100),
                LookDirection      = new Vector3D(0, 0, -1),
                UpDirection        = new Vector3D(0, 1, 0),
                Width              = width,
                NearPlaneDistance  = 0.1,
                FarPlaneDistance   = Math.Max(bounds.SizeZ, 1) * 50 + 1000,
            };

            var viewport = new Viewport3D
            {
                Width = options.Width,
                Height = options.Height,
                ClipToBounds = true,
                Camera = camera,
            };
            viewport.Children.Add(sceneRoot);

            Brush backgroundBrush = options.Background.HasValue
                ? new SolidColorBrush(options.Background.Value)
                : Brushes.Transparent;
            var border = new Border
            {
                Width = options.Width,
                Height = options.Height,
                Background = backgroundBrush,
                Child = viewport,
            };
            border.Measure(new Size(options.Width, options.Height));
            border.Arrange(new Rect(0, 0, options.Width, options.Height));
            border.UpdateLayout();

            // RenderTargetBitmap braucht Pixel-Dim = Layout * (DPI/96),
            // sonst wird das Visual bei DPI != 96 geclippt.
            double scale = options.Dpi / 96.0;
            int pxW = (int)Math.Ceiling(options.Width  * scale);
            int pxH = (int)Math.Ceiling(options.Height * scale);
            var bmp = new RenderTargetBitmap(
                pxW, pxH, options.Dpi, options.Dpi, PixelFormats.Pbgra32);
            bmp.Render(border);
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
