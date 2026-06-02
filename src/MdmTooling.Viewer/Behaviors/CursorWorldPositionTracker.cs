using System.Windows;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Behaviors;

/// Liest pro MouseMove die 3D-Welt-Position der Maus aus einem
/// <see cref="HelixViewport3D"/> und schreibt sie in eine
/// <see cref="CursorPositionVm"/>. Picking-Reihenfolge:
///   1) Mesh-Hit-Test (Helix's <c>Viewport3DHelper.FindNearestPoint</c>)
///   2) Fallback: Schnittpunkt mit XY-Welt-Ebene (Z=0)
///
/// Throttled auf ~30 Hz via DispatcherTimer — der Mesh-Hit-Test
/// traversiert die ganze Szene; bei grossen Asms ist 60+ Hz teuer und
/// liefert visuell keine bessere UX.
///
/// DPI-aware automatisch: <c>MouseEventArgs.GetPosition(viewport)</c>
/// liefert DIU (96-DPI-equivalente Koordinaten). Helix's Viewport3DHelper
/// rechnet ebenfalls in DIU. Win32-<c>Cursor.Position</c> waere PIXEL und
/// braeuchte zusaetzliche <c>VisualTreeHelper.GetDpi()</c>-Skalierung —
/// daher hier bewusst nicht verwendet.
public static class CursorWorldPositionTracker
{
    private sealed class State
    {
        public Point LastPosition;
        public bool HasPending;
        public required HelixViewport3D Viewport;
        public required CursorPositionVm Vm;
        public required DispatcherTimer Timer;
    }

    public static void Attach(HelixViewport3D viewport, CursorPositionVm vm)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        var state = new State
        {
            Viewport = viewport,
            Vm = vm,
            Timer = timer,
        };

        timer.Tick += (_, _) =>
        {
            if (!state.HasPending) return;
            state.HasPending = false;
            UpdatePosition(state);
        };

        viewport.MouseMove += (_, e) =>
        {
            state.LastPosition = e.GetPosition(viewport);
            state.HasPending = true;
            if (!timer.IsEnabled) timer.Start();
        };
        viewport.MouseLeave += (_, _) =>
        {
            state.HasPending = false;
            timer.Stop();
            vm.IsValid = false;
        };
    }

    private static void UpdatePosition(State state)
    {
        try
        {
            // 1) Mesh-Hit — gibt den Welt-Punkt der getroffenen Mesh-
            //    Oberflaeche zurueck. Klappt fuer Body-Geometrie und
            //    auch fuer geclippte Schnitt-Flaechen (Section-Mode).
            var hit = Viewport3DHelper.FindNearestPoint(
                state.Viewport.Viewport, state.LastPosition);
            if (hit is { } p)
            {
                state.Vm.X = p.X;
                state.Vm.Y = p.Y;
                state.Vm.Z = p.Z;
                state.Vm.IsValid = true;
                return;
            }

            // 2) Fallback — Maus zeigt auf leeren Bereich. Strahl von der
            //    Camera durch die Maus-Position, schneide gegen XY-Welt-
            //    Ebene (Punkt 0,0,0 mit Normale +Z). Liefert die Welt-
            //    Koordinate auf der Werkstueck-Auflage-Ebene.
            var plane = Viewport3DHelper.UnProject(
                state.Viewport.Viewport, state.LastPosition,
                new Point3D(0, 0, 0), new Vector3D(0, 0, 1));
            if (plane is { } pl)
            {
                state.Vm.X = pl.X;
                state.Vm.Y = pl.Y;
                state.Vm.Z = pl.Z;
                state.Vm.IsValid = true;
                return;
            }

            state.Vm.IsValid = false;
        }
        catch
        {
            state.Vm.IsValid = false;
        }
    }
}
