using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf;

namespace MdmTooling.Viewer.Behaviors;

/// Attached behavior: mirrors an <see cref="IList"/> of <see cref="Visual3D"/>
/// (typically an <see cref="System.Collections.ObjectModel.ObservableCollection{Visual3D}"/>)
/// onto a <see cref="HelixViewport3D"/>'s Children collection. Add / Remove /
/// Reset are propagated; on every change a deferred ZoomExtents() runs at
/// ContextIdle priority so the camera frames the new geometry.
///
/// XAML:
///     &lt;h:HelixViewport3D b:HelixBindings.ItemsSource="{Binding Detail.SceneItems}" .../&gt;
///
/// The viewport itself stays a single, persistent visual tree node — Visual3D
/// items therefore only have ONE parent for their entire lifetime, which
/// avoids the "Specified Visual is already a child of another Visual"
/// exception we used to hit when migrating items between two viewport pairs.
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

            DeferZoomAndOrient(viewport);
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
                break;
        }
        DeferZoomAndOrient(viewport);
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
            try { vp.ZoomExtents(200); }
            catch { /* leerer Viewport / Camera nicht init — best-effort */ }
        }
    }

    /// Sets a stable side-view (R-face of the navigation cube) and runs
    /// ZoomExtents at ContextIdle so layout has settled. Without the deferral
    /// the very first frame can ZoomExtents on a zero-size viewport, leaving
    /// the camera misplaced and the model invisible.
    private static void DeferZoomAndOrient(HelixViewport3D viewport)
    {
        viewport.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (viewport.Camera is ProjectionCamera cam)
                {
                    cam.Position      = new Point3D(0, -1000, 0);
                    cam.LookDirection = new Vector3D(0, 1000, 0);
                    cam.UpDirection   = new Vector3D(0, 0, 1);
                }
                viewport.UpdateLayout();
                viewport.ZoomExtents(0);
            }
            catch { /* best-effort */ }
        }), DispatcherPriority.ContextIdle);
    }
}
