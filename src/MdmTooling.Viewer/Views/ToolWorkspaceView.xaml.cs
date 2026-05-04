using System.Windows;
using System.Windows.Controls;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Behaviors;
using MdmTooling.Viewer.Services;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Views;

public partial class ToolWorkspaceView : UserControl
{
    public ToolWorkspaceView() => InitializeComponent();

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

    private static ContextMenu? FindParentContextMenu(DependencyObject d)
    {
        for (var cur = d; cur != null; cur = LogicalTreeHelper.GetParent(cur))
            if (cur is ContextMenu cm) return cm;
        return null;
    }
}
