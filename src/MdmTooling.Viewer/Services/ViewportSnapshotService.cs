using System.Windows.Media;
using System.Windows.Media.Imaging;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Behaviors;

namespace MdmTooling.Viewer.Services;

/// Erzeugt einen Bitmap-Snapshot eines <see cref="HelixViewport3D"/>.
/// Wird von beiden Datenblatt-Exportern (Assembly + Komponente) genutzt:
/// Live-Viewport-Snapshot enthaelt die volle Visual-Hierarchie inkl.
/// Bemassung, Edge-Outlines, Body-Farben — daher der primaere Bild-
/// Lieferant fuer den Datenblatt-Hero.
///
/// Strategie: Camera + Background werden temporaer auf "Top + weiss"
/// gesetzt, gerendert, dann original-State im finally restauriert. Da
/// der ganze Block synchron im UI-Thread laeuft (kein Dispatcher-Yield)
/// sieht der User kein Flackern.
public static class ViewportSnapshotService
{
    /// Snapshot in Top-View mit weissem Hintergrund — passend fuer
    /// Datenblatt-Hero. Maus-Interaktion / Camera-Position des Users
    /// bleiben unveraendert (Werte werden im finally restauriert).
    public static BitmapSource? CaptureTopWhite(HelixViewport3D vp)
    {
        if (vp.Camera is not System.Windows.Media.Media3D.ProjectionCamera cam)
            return null;
        var oldPos  = cam.Position;
        var oldLook = cam.LookDirection;
        var oldUp   = cam.UpDirection;
        var oldBg   = vp.Background;
        try
        {
            vp.Background = Brushes.White;
            HelixBindings.ApplyCameraView(vp, "top");

            var w = (int)Math.Max(640, vp.ActualWidth);
            var h = (int)Math.Max(360, vp.ActualHeight);
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(vp);
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
        finally
        {
            cam.Position      = oldPos;
            cam.LookDirection = oldLook;
            cam.UpDirection   = oldUp;
            vp.Background     = oldBg;
        }
    }
}
