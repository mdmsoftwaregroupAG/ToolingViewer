using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Behaviors;
using MdmTooling.Viewer.Services;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Views;

public partial class ToolWorkspaceView : UserControl
{
    private bool _listSubscribed;

    public ToolWorkspaceView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// Beim ersten Laden: AssemblyListVm-PropertyChanged abonnieren
    /// (DataGrid-ScrollIntoView nach Selection-Wechsel) + Snapshot-Provider
    /// fuer den HTML-Export setzen (rendert AsmViewport zu BitmapSource).
    /// Subscribe-Once via Flag — Loaded kann mehrfach feuern.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_listSubscribed) return;
        if (DataContext is not MainVm vm) return;
        vm.List.PropertyChanged += OnListPropertyChanged;
        // Snapshot-Provider fuer HTML-Datenblatt: rendert das aktive
        // Asm-Viewport in eine BitmapSource. Bei Render-Fehler null —
        // der Exporter laesst dann den 3D-Block weg.
        vm.Detail.ViewportSnapshotProvider = () => ViewportSnapshotService.CaptureTopWhite(AsmViewport);
        // Maus-Welt-Position-Tracker fuer beide Viewports im Workspace —
        // schreibt in vm.Cursor (Status-Bar zeigt das Display-Property).
        CursorWorldPositionTracker.Attach(AsmViewport, vm.Cursor);
        CursorWorldPositionTracker.Attach(CompViewport, vm.Cursor);
        _listSubscribed = true;
    }

    private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AssemblyListVm.SelectedRow)) return;
        if (sender is not AssemblyListVm list || list.SelectedRow is null) return;
        var row = list.SelectedRow;
        // Background-Prio: ScrollIntoView muss nach dem evtl. Visibility-
        // Wechsel + Layout-Pass laufen. Wenn das DataGrid beim Selection-
        // Set noch collapsed ist (z.B. waehrend Workspace-Switch), sind
        // die Container nicht generiert — Background-Dispatch wartet bis
        // nach dem Render-Pass und der Scroll klappt.
        Dispatcher.BeginInvoke(new Action(() => AsmDataGrid.ScrollIntoView(row)),
            DispatcherPriority.Background);
    }

    /// Click-Handler fuer die "Ansicht"-Sub-Menue-Eintraege im Viewport-
    /// ContextMenu. Der View-Name kommt aus <c>MenuItem.Tag</c> ("front",
    /// "back", "top", "bottom", "left", "right", "iso"); das Ziel-Viewport
    /// wird ueber den PlacementTarget des umschliessenden ContextMenu's
    /// aufgeloest.
    private void OnSetView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string view) return;

        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is HelixViewport3D vp)
            HelixBindings.ApplyCameraView(vp, view);
    }

    /// Click-Handler fuer das "Schnitt"-Sub-Menue. Setzt die SectionMode-
    /// Property an der jeweils zustaendigen VM (Detail fuer Asm-, Component
    /// fuer Comp-Viewport). Die VM triggert dann via partial-OnChanged das
    /// Re-Apply auf der aktuellen Szene und schaltet den Slider sichtbar.
    private void OnSetSection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string tag) return;

        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is not HelixViewport3D vp) return;
        if (DataContext is not MainVm vm) return;

        var mode = tag.ToLowerInvariant() switch
        {
            "x" => SectionMode.X,
            "y" => SectionMode.Y,
            "z" => SectionMode.Z,
            _   => SectionMode.None,
        };

        if (vp.Name == "AsmViewport")  vm.Detail.SectionMode = mode;
        else if (vp.Name == "CompViewport") vm.Component.SectionMode = mode;
    }

    /// Click-Handler fuer den "Farbe..."-MenuItem. Nutzt den aktuell
    /// selektierten Body (persistente Selektion vom HoverHighlightBehavior).
    /// Wenn keine Selektion (User hat noch nicht links auf einen Body
    /// geklickt) silent no-op — der MenuItem bleibt enabled, das Ausgrauen
    /// waere zusaetzlicher Binding-Aufwand fuer einen Edge-Case.
    private void OnEditBodyColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is not HelixViewport3D vp) return;
        var body = HoverHighlightBehavior.GetSelectedBody(vp);
        if (body is null) return;
        BodyColorEditorWindow.OpenFor(body, Window.GetWindow(this));
    }

    /// Click-Handler fuer das Bauteile-Tabelle-ContextMenu "In Komponenten-
    /// Bibliothek anzeigen". Das ContextMenu haengt am DataGridRow (siehe
    /// DataGrid.Resources im XAML), via PlacementTarget bekomme ich die Row
    /// und damit die zugehoerige <see cref="ChildRowVm"/>.
    private async void OnShowChildInLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi) return;
        var menu = FindParentContextMenu(mi);
        if (menu?.PlacementTarget is not DataGridRow row) return;
        if (row.Item is not ViewModels.ChildRowVm child) return;
        if (DataContext is not ViewModels.MainVm vm) return;
        await vm.ShowComponentInLibraryAsync(child.CompId);
    }

    /// Click-Handler fuer das Viewport-ContextMenu "In Komponenten-
    /// Bibliothek anzeigen" (Asm + Comp Viewport). Nutzt
    /// <see cref="ViewModels.AssemblyDetailVm.SelectedChild"/> — wird
    /// vom Linksklick auf den Body via SelectChildByVisualCommand
    /// gesetzt. User-Workflow: Linksklick auf Body → Rechtsklick →
    /// "In Komponenten-Bibliothek anzeigen". Bei Rechtsklick ohne
    /// vorherige Linksklick-Selektion wird der zuletzt selektierte
    /// Child genutzt; ist keiner gesetzt → silent no-op.
    private async void OnShowSelectedInLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainVm vm) return;
        if (vm.Detail.SelectedChild is not { } child) return;
        await vm.ShowComponentInLibraryAsync(child.CompId);
    }

    private static ContextMenu? FindParentContextMenu(DependencyObject d)
    {
        for (var cur = d; cur != null; cur = LogicalTreeHelper.GetParent(cur))
            if (cur is ContextMenu cm) return cm;
        return null;
    }
}
