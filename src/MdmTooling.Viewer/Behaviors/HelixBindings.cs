using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf;

namespace MdmTooling.Viewer.Behaviors;

/// Attached behavior: mirrors an <see cref="IList"/> of <see cref="Visual3D"/>
/// (typically an <see cref="System.Collections.ObjectModel.ObservableCollection{Visual3D}"/>)
/// onto a <see cref="HelixViewport3D"/>'s Children collection.
///
/// Camera-Reset wird AUSSCHLIESSLICH bei initialer Bindung und bei
/// <see cref="NotifyCollectionChangedAction.Reset"/> ausgeloest — In-place
/// Add/Remove/Replace lassen die User-Kamera unangetastet, damit Toggles wie
/// Show3D, ShowDxf, ShowDimension oder DXF-Layer den Zoom-/Rotationszustand
/// nicht zerschiessen.
///
/// XAML:
///     &lt;h:HelixViewport3D b:HelixBindings.ItemsSource="{Binding Detail.SceneItems}" .../&gt;
///
/// Der Viewport bleibt ein einziger, persistenter Visual-Tree-Knoten — Visual3D
/// items haben damit nur EINEN Parent fuer ihre gesamte Lebenszeit, was die
/// "Specified Visual is already a child of another Visual"-Exception vermeidet,
/// die beim Migrieren zwischen zwei Viewport-Paaren aufgetreten ist.
public static class HelixBindings
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.RegisterAttached(
            "ItemsSource",
            typeof(IList),
            typeof(HelixBindings),
            new PropertyMetadata(null, OnItemsSourceChanged));

    public static IList? GetItemsSource(DependencyObject d) =>
        (IList?)d.GetValue(ItemsSourceProperty);

    public static void SetItemsSource(DependencyObject d, IList? value) =>
        d.SetValue(ItemsSourceProperty, value);

    /// Holder for the per-instance NotifyCollectionChanged handler so we can
    /// detach it cleanly when the binding source changes.
    private static readonly DependencyProperty HandlerProperty =
        DependencyProperty.RegisterAttached(
            "Handler",
            typeof(NotifyCollectionChangedEventHandler),
            typeof(HelixBindings),
            new PropertyMetadata(null));

    /// Marker damit der PreviewMouseWheel-Handler nur einmal pro Viewport
    /// registriert wird, auch wenn OnItemsSourceChanged mehrfach feuert.
    private static readonly DependencyProperty WheelGuardAttachedProperty =
        DependencyProperty.RegisterAttached(
            "WheelGuardAttached",
            typeof(bool),
            typeof(HelixBindings),
            new PropertyMetadata(false));

    /// Markiert "Kamera muss bei naechster Gelegenheit auf die Szene neu
    /// geframed werden". Wird von OnItemsSourceChanged + Reset gesetzt; Adds
    /// re-triggern dann TryFrame, sobald der Viewport Inhalt hat. So
    /// ueberlebt das Framing async DB-Loads (Clear -&gt; await -&gt; viele Adds).
    private static readonly DependencyProperty PendingFrameProperty =
        DependencyProperty.RegisterAttached(
            "PendingFrame",
            typeof(bool),
            typeof(HelixBindings),
            new PropertyMetadata(false));

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HelixViewport3D viewport) return;

        if (e.OldValue is INotifyCollectionChanged oldNotify
            && d.GetValue(HandlerProperty) is NotifyCollectionChangedEventHandler oldHandler)
        {
            oldNotify.CollectionChanged -= oldHandler;
        }

        viewport.Children.Clear();
        d.SetValue(HandlerProperty, null);

        if (e.NewValue is IList list)
        {
            foreach (var item in list)
                if (item is Visual3D v) TryAdd(viewport, v);

            if (e.NewValue is INotifyCollectionChanged notify)
            {
                NotifyCollectionChangedEventHandler h = (_, args) => Sync(viewport, list, args);
                d.SetValue(HandlerProperty, h);
                notify.CollectionChanged += h;
            }

            AttachWheelGuard(viewport);
            RequestFrame(viewport);
        }
    }

    /// Insurance Policy gegen ZoomExtents-Animations-Lock: Vor jedem Wheel-
    /// Event etwaige Width-Animation entfernen. Deckt auch Pfade ab, die wir
    /// nicht selbst kontrollieren (z.B. <c>ZoomExtentsWhenLoaded</c> oder
    /// Helix-interne ZoomExtents-Aufrufe). Tunnel-Phase damit auch wir
    /// drankommen bevor HelixToolkit's CameraController den Wheel verarbeitet.
    private static void AttachWheelGuard(HelixViewport3D viewport)
    {
        if ((bool)viewport.GetValue(WheelGuardAttachedProperty)) return;
        viewport.PreviewMouseWheel += OnViewportPreviewMouseWheel;
        viewport.SetValue(WheelGuardAttachedProperty, true);
    }

    private static void OnViewportPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is HelixViewport3D vp)
        {
            ClearOrthographicWidthAnimation(vp);
            EnsureWideClipPlanes(vp);
        }
    }

    private static void Sync(HelixViewport3D viewport, IList list, NotifyCollectionChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add:
                if (args.NewItems != null)
                    foreach (var item in args.NewItems)
                        if (item is Visual3D v) TryAdd(viewport, v);
                // Wenn ein vorheriger Reset/Bind ein Frame angefordert hat, der
                // aber auf leerem Viewport gelaufen ist, jetzt nachholen.
                if ((bool)viewport.GetValue(PendingFrameProperty))
                    ScheduleTryFrame(viewport);
                break;

            case NotifyCollectionChangedAction.Remove:
                if (args.OldItems != null)
                    foreach (var item in args.OldItems)
                        if (item is Visual3D v) viewport.Children.Remove(v);
                break;

            case NotifyCollectionChangedAction.Replace:
                if (args.OldItems != null)
                    foreach (var item in args.OldItems)
                        if (item is Visual3D v) viewport.Children.Remove(v);
                if (args.NewItems != null)
                    foreach (var item in args.NewItems)
                        if (item is Visual3D v) TryAdd(viewport, v);
                break;

            case NotifyCollectionChangedAction.Reset:
                viewport.Children.Clear();
                foreach (var item in list)
                    if (item is Visual3D v) TryAdd(viewport, v);
                RequestFrame(viewport);
                break;
        }
    }

    private static void TryAdd(HelixViewport3D viewport, Visual3D v)
    {
        try { viewport.Children.Add(v); }
        catch (ArgumentException) { /* already a child elsewhere — skip */ }
    }

    /// Attached property fuer Overlay-"Fit All"-Buttons: bindet einen
    /// <see cref="ButtonBase"/> auf einen <see cref="HelixViewport3D"/>.
    /// Beim Klick wird <c>ZoomExtents(0)</c> auf dem Ziel-Viewport gerufen.
    ///
    /// XAML:
    ///     &lt;Button b:HelixBindings.FitAllTarget="{Binding ElementName=AsmViewport}" .../&gt;
    public static readonly DependencyProperty FitAllTargetProperty =
        DependencyProperty.RegisterAttached(
            "FitAllTarget",
            typeof(HelixViewport3D),
            typeof(HelixBindings),
            new PropertyMetadata(null, OnFitAllTargetChanged));

    public static HelixViewport3D? GetFitAllTarget(DependencyObject d) =>
        (HelixViewport3D?)d.GetValue(FitAllTargetProperty);

    public static void SetFitAllTarget(DependencyObject d, HelixViewport3D? value) =>
        d.SetValue(FitAllTargetProperty, value);

    private static void OnFitAllTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase btn) return;
        btn.Click -= OnFitAllClick;
        if (e.NewValue is HelixViewport3D)
            btn.Click += OnFitAllClick;
    }

    private static void OnFitAllClick(object sender, RoutedEventArgs e)
    {
        if (sender is ButtonBase btn && GetFitAllTarget(btn) is HelixViewport3D vp)
        {
            try
            {
                // Fit All = "Reset auf Default" — Kamera zurueck auf U-Face
                // und auf Szene zoomen. Damit ist Fit-All ein verlaesslicher
                // Reset-Knopf und nicht nur ein Zoom-Reset.
                ApplyDefaultView(vp);
                vp.ZoomExtents(0);
                ClearOrthographicWidthAnimation(vp);
            }
            catch { /* leerer Viewport / Camera nicht init — best-effort */ }
        }
    }

    /// Default-Ansicht = "Oben"-Face (Top-View): Camera bei +Z, schaut runter.
    /// Initial-Frame und nach Item-Wechsel zeigt der Viewport von oben auf
    /// das Bauteil. Die UpDirection ist +Y damit die XY-Welt-Ebene (DXF +
    /// Bemassung) frontal sichtbar ist. Per Cube oder Kontextmenue kann man
    /// jederzeit auf andere Sichten wechseln.
    private static void ApplyDefaultView(HelixViewport3D viewport)
    {
        if (viewport.Camera is not ProjectionCamera cam) return;
        cam.Position      = new Point3D(0, 0, 1000);
        cam.LookDirection = new Vector3D(0, 0, -1000);
        cam.UpDirection   = new Vector3D(0, 1, 0);
        EnsureWideClipPlanes(viewport);
    }

    /// Setzt eine Standard-CAD-Ansicht (Front/Back/Top/Bottom/Left/Right/Iso)
    /// auf den uebergebenen Viewport und framed die Szene anschliessend neu.
    /// Wird vom Kontext-Menue im <c>ToolWorkspaceView</c> genutzt.
    public static void ApplyCameraView(HelixViewport3D vp, string view)
    {
        if (vp.Camera is not ProjectionCamera cam) return;

        const double D = 1000.0;
        Point3D pos;
        Vector3D look;
        Vector3D up;

        switch (view)
        {
            case "front":  pos = new Point3D( 0, -D,  0); look = new Vector3D( 0,  D,  0); up = new Vector3D(0, 0, 1); break;
            case "back":   pos = new Point3D( 0,  D,  0); look = new Vector3D( 0, -D,  0); up = new Vector3D(0, 0, 1); break;
            case "top":    pos = new Point3D( 0,  0,  D); look = new Vector3D( 0,  0, -D); up = new Vector3D(0, 1, 0); break;
            case "bottom": pos = new Point3D( 0,  0, -D); look = new Vector3D( 0,  0,  D); up = new Vector3D(0, 1, 0); break;
            case "left":   pos = new Point3D(-D,  0,  0); look = new Vector3D( D,  0,  0); up = new Vector3D(0, 0, 1); break;
            case "right":  pos = new Point3D( D,  0,  0); look = new Vector3D(-D,  0,  0); up = new Vector3D(0, 0, 1); break;
            case "iso":    pos = new Point3D( D, -D,  D); look = new Vector3D(-D,  D, -D); up = new Vector3D(0, 0, 1); break;
            default: return;
        }

        cam.Position      = pos;
        cam.LookDirection = look;
        cam.UpDirection   = up;
        EnsureWideClipPlanes(vp);

        try
        {
            vp.UpdateLayout();
            vp.ZoomExtents(0);
            ClearOrthographicWidthAnimation(vp);
        }
        catch { /* leerer Viewport / Camera nicht init — best-effort */ }
    }

    /// HelixToolkit's <c>ZoomExtents</c> setzt bei OrthographicCamera eine WPF-
    /// Animation auf <see cref="OrthographicCamera.WidthProperty"/>. Default ist
    /// <see cref="FillBehavior.HoldEnd"/> — nach Ablauf bleibt die Animation
    /// als Hold am Property kleben und ueberschattet jedes nachfolgende
    /// <c>Width = ...</c> (Wheel-Zoom). Wir entfernen die Animation explizit
    /// und uebernehmen den aktuellen Wert als Local-Value, damit Wheel-Zoom
    /// wieder durchgreift.
    private static void ClearOrthographicWidthAnimation(HelixViewport3D vp)
    {
        if (vp.Camera is not OrthographicCamera ortho) return;
        var current = ortho.Width;
        ortho.BeginAnimation(OrthographicCamera.WidthProperty, null);
        ortho.Width = current;
    }

    /// Fix gegen "Modell verschwindet beim Zoomen in Achs-Ansichten (z.B. Oben)":
    /// HelixToolkit's Zoom-um-Mauspunkt verschiebt bei der OrthographicCamera die
    /// Position entlang der Blickrichtung. Bei positiver Near-Plane geraet das
    /// Modell dabei schnell HINTER die Near-Plane und wird komplett weggeclippt.
    /// Loesung: Near-Plane weit NEGATIV (bei Orthographic zulaessig — rendert auch
    /// Geometrie "hinter" der Kamera-Ebene) und Far-Plane weit positiv. Die
    /// lineare Ortho-Tiefe behaelt trotz grossem Bereich genug Praezision fuer
    /// die Kanten-Outlines (≈0,012 mm Aufloesung bei 200k-Bereich / 24-bit).
    private const double OrthoNearPlane = -100000.0;
    private const double OrthoFarPlane  =  100000.0;
    private static void EnsureWideClipPlanes(HelixViewport3D vp)
    {
        if (vp.Camera is not OrthographicCamera ortho) return;
        if (ortho.NearPlaneDistance != OrthoNearPlane) ortho.NearPlaneDistance = OrthoNearPlane;
        if (ortho.FarPlaneDistance  != OrthoFarPlane)  ortho.FarPlaneDistance  = OrthoFarPlane;
    }

    /// Markiert den Viewport als "framing pending" und plant einen TryFrame-
    /// Versuch bei naechstem ContextIdle ein. Falls der Viewport zu dem
    /// Zeitpunkt noch leer ist (Clear -&gt; await -&gt; Adds), bleibt das Flag
    /// gesetzt und der naechste Add-Event triggert einen erneuten Versuch.
    private static void RequestFrame(HelixViewport3D viewport)
    {
        viewport.SetValue(PendingFrameProperty, true);
        ScheduleTryFrame(viewport);
    }

    private static void ScheduleTryFrame(HelixViewport3D viewport)
    {
        viewport.Dispatcher.BeginInvoke(new Action(() => TryFrame(viewport)),
            DispatcherPriority.ContextIdle);
    }

    /// Setzt eine stabile Side-View (R-face des Navigations-Cube) und ruft
    /// ZoomExtents — aber nur wenn der Viewport bereits Inhalt hat. Auf einem
    /// leeren Viewport (z.B. zwischen Clear() und nachfolgenden Adds) wuerde
    /// ZoomExtents die Kamera in einen ungueltigen Zustand bringen; in dem
    /// Fall lassen wir das Flag stehen und versuchen es beim naechsten Add
    /// erneut.
    private static void TryFrame(HelixViewport3D viewport)
    {
        if (!(bool)viewport.GetValue(PendingFrameProperty)) return;
        if (viewport.Children.Count == 0) return;
        try
        {
            ApplyDefaultView(viewport);
            viewport.UpdateLayout();
            viewport.ZoomExtents(0);
            ClearOrthographicWidthAnimation(viewport);
            viewport.SetValue(PendingFrameProperty, false);
        }
        catch { /* best-effort */ }
    }
}
