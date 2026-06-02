using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Behaviors;
using MdmTooling.Viewer.Services;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Views;

public partial class ComponentLibraryView : UserControl
{
    private bool _libSubscribed;

    public ComponentLibraryView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// Beim ersten Laden: ComponentLibraryVm-PropertyChanged abonnieren,
    /// damit Selection-Wechsel (z.B. via "In Komponenten-Bibliothek
    /// anzeigen" aus der Bauteile-Tabelle) das DataGrid zur Zeile scrollt.
    /// Subscribe-Once via Flag — Loaded kann theoretisch mehrfach feuern.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_libSubscribed) return;
        if (DataContext is not MainVm vm) return;
        vm.ComponentLibrary.PropertyChanged += OnLibraryPropertyChanged;
        // Maus-Welt-Position-Tracker fuer den Bibliotheks-Viewport.
        CursorWorldPositionTracker.Attach(LibraryViewport, vm.Cursor);
        // Snapshot-Provider fuer HTML-Datenblatt: rendert den Library-
        // Viewport in Top-View + weiss. Live-Snapshot enthaelt Bemassung
        // (siehe ComponentDetailVm.UpdateDimensionVisual) und Edge-
        // Outlines im 96-DPI-Native-Look.
        vm.ComponentLibrary.ViewportSnapshotProvider = () =>
            ViewportSnapshotService.CaptureTopWhite(LibraryViewport);
        _libSubscribed = true;
    }

    private void OnLibraryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ComponentLibraryVm.SelectedRow)) return;
        if (sender is not ComponentLibraryVm lib || lib.SelectedRow is null) return;
        var row = lib.SelectedRow;
        // Background-Prio: ScrollIntoView muss nach dem evtl. Visibility-
        // Wechsel + Layout-Pass laufen. Wenn das DataGrid beim Selection-
        // Set noch collapsed ist (Library war nicht aktiv), sind die
        // Container nicht generiert — Background-Dispatch wartet bis nach
        // dem Render-Pass und der Scroll klappt.
        Dispatcher.BeginInvoke(new Action(() => ComponentDataGrid.ScrollIntoView(row)),
            DispatcherPriority.Background);
    }

    /// Click-Handler fuer die "Ansicht"-MenuItems im Library-Viewport.
    /// Nutzt dasselbe Pattern wie ToolWorkspaceView — View-Name aus
    /// MenuItem.Tag, Ziel-Viewport ueber PlacementTarget aufgeloest.
    private void OnSetView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string view) return;

        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is HelixViewport3D vp)
            HelixBindings.ApplyCameraView(vp, view);
    }

    /// Schnitt-MenuItems → setzt SectionMode auf der LibraryComponent-VM.
    /// Eigene Variante (ohne ToolWorkspaceView's Asm/Comp-Switch), weil
    /// in der Bibliothek nur ein einziger Viewport existiert.
    private void OnSetSection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string tag) return;
        if (DataContext is not MainVm vm) return;

        var mode = tag.ToLowerInvariant() switch
        {
            "x" => SectionMode.X,
            "y" => SectionMode.Y,
            "z" => SectionMode.Z,
            _   => SectionMode.None,
        };
        vm.LibraryComponent.SectionMode = mode;
    }

    /// Click-Handler fuer "Farbe..." im Library-Viewport. Identisch zum
    /// ToolWorkspaceView-Pattern — selektierten Body aus Behavior-Cache
    /// holen, Editor oeffnen.
    private void OnEditBodyColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is not HelixViewport3D vp) return;
        var body = HoverHighlightBehavior.GetSelectedBody(vp);
        if (body is null) return;
        BodyColorEditorWindow.OpenFor(body, Window.GetWindow(this));
    }

    private static ContextMenu? FindParentContextMenu(DependencyObject d)
    {
        for (var cur = d; cur != null; cur = LogicalTreeHelper.GetParent(cur))
            if (cur is ContextMenu cm) return cm;
        return null;
    }
}
