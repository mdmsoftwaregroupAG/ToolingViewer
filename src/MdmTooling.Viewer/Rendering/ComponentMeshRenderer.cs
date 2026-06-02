using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MdmTooling.Core.Formats;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.Rendering;

/// Default-Implementierung von <see cref="IThumbnailRenderer"/> fuer MdmPrt-
/// Mesh-Files. Liefert ein Bitmap im Live-Viewer-Look (Body-Farben aus dem
/// PRT, CAD-Light-Rig) — aber bewusst OHNE Bemassung. Bemassung ist eine
/// separate Verantwortung (Property-Lookup + Visual-Bau), die ggf. in einem
/// Decorator-Renderer oder einem Bemassungs-eigenen Renderer leben sollte.
///
/// Muss vom UI-Thread gerufen werden, weil das WPF-Visual-System dort
/// gehoert. Stateless ausser dem internen <see cref="MdmPrtReader"/> —
/// thread-safe wenn nur ein Thread (UI) den Renderer benutzt.
public sealed class ComponentMeshRenderer : IThumbnailRenderer
{
    private readonly MdmPrtReader _reader = new();

    public BitmapSource? Render(string meshPath, ThumbnailRenderOptions options)
    {
        if (string.IsNullOrWhiteSpace(meshPath) || !File.Exists(meshPath))
            return null;

        try
        {
            var doc = _reader.Read(meshPath, decodeMesh: true);
            var bb = doc.BoundingBox;
            if (bb.SizeX <= 0 && bb.SizeY <= 0 && bb.SizeZ <= 0)
                return null;

            var compId = options.CompId ?? Path.GetFileNameWithoutExtension(meshPath);
            var fallback = Visual3DHelpers.ColorForId(compId);
            var meshVisual = Visual3DHelpers.BuildBodiesVisual(doc, fallback, compId);

            var sceneRoot = new ModelVisual3D();
            sceneRoot.Children.Add(LightingHelper.CreateCadLightRig());
            sceneRoot.Children.Add(meshVisual);

            var bounds = new Rect3D(bb.MinX, bb.MinY, bb.MinZ, bb.SizeX, bb.SizeY, bb.SizeZ);
            double aspect = (double)options.Width / options.Height;
            var camera = CameraPresets.CreateCamera(
                bounds, options.View, aspect,
                options.FieldOfViewDeg, options.Margin);

            var viewport = new Viewport3D
            {
                Width = options.Width,
                Height = options.Height,
                ClipToBounds = true,
                Camera = camera,
            };
            viewport.Children.Add(sceneRoot);

            // Border-Wrapper traegt die Background-Farbe; Viewport3D selbst
            // zeichnet keinen Hintergrund. Transparent = Brushes.Transparent
            // (NICHT null — sonst landet das Composite ohne Alpha-Channel).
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

            // RenderTargetBitmap rendert das Visual bei der gegebenen DPI —
            // ein Visual mit Layout-Size W x H DIU wird bei DPI X intern zu
            // W*X/96 x H*X/96 Pixeln. Damit kein Clipping entsteht muss die
            // Bitmap die volle Pixel-Groesse haben (Layout * DPI/96).
            // Frueher fix: Bitmap = (W, H, 192, 192) → Visual rendert bei 192,
            // Bitmap ist aber nur W x H px → nur Top-Left-Quadrant sichtbar,
            // Mesh-Center landet in der unteren rechten Bitmap-Ecke.
            double scale = options.Dpi / 96.0;
            int pxW = (int)Math.Ceiling(options.Width  * scale);
            int pxH = (int)Math.Ceiling(options.Height * scale);
            var bmp = new RenderTargetBitmap(
                pxW, pxH,
                options.Dpi, options.Dpi,
                PixelFormats.Pbgra32);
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
