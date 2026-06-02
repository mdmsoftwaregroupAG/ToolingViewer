using System.Windows;
using System.Windows.Media.Media3D;
using MdmTooling.Viewer.Services;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Views;

/// Modaler Dialog fuer die Body-Farb-Auswahl. Live-Preview ist im VM
/// als Action-Callback verkabelt — der Caller setzt damit die Farbe
/// am 3D-Body waehrend der User schiebt. <see cref="DialogResult"/>
/// signalisiert OK (true) vs Cancel/Abbrechen (false); bei Cancel
/// stellt <see cref="OpenFor"/> die Pre-Dialog-Farbe wieder her.
public partial class BodyColorEditorWindow : Window
{
    public BodyColorEditorWindow(BodyColorEditorVm vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    /// Convenience-API fuer Code-behind-Aufrufe. Liest die Body-Marker
    /// (DiffuseBrush, Name, Kind, OriginalColor) per Attached-Property,
    /// hookt den Live-Preview auf den Brush, oeffnet den Dialog modal
    /// und macht bei Cancel die Vor-Dialog-Farbe wieder her. Macht
    /// nichts, wenn das uebergebene Visual kein gemarkter Body ist.
    /// Das Selektions-Highlight (blaue Edges) wird vom HoverHighlight-
    /// Behavior persistent gemanagt — der Dialog selber malt nichts an.
    public static void OpenFor(Visual3D? body, Window? owner = null)
    {
        if (body is not ModelVisual3D mv) return;
        var brush = Visual3DHelpers.GetDiffuseBrush(mv);
        if (brush is null) return;

        var name = Visual3DHelpers.GetBodyName(mv);
        var kind = Visual3DHelpers.GetBodyKind(mv);
        var original = Visual3DHelpers.GetOriginalDiffuseColor(mv);
        var key = Visual3DHelpers.GetBodyKey(mv);
        var preDialog = brush.Color;

        var vm = new BodyColorEditorVm(name, kind.DisplayName(), brush.Color, original)
        {
            LivePreview = c => brush.Color = c,
        };

        var dlg = new BodyColorEditorWindow(vm) { Owner = owner };
        if (dlg.ShowDialog() == true)
        {
            // Persistenz: bei Original-Wert den Override-Eintrag entfernen
            // (kein Muell in body_colors.json fuer unveraenderte Bodies),
            // sonst die neue Farbe schreiben.
            if (!string.IsNullOrEmpty(key))
            {
                if (brush.Color == original)
                    BodyColorOverrides.Remove(key);
                else
                    BodyColorOverrides.Set(key, brush.Color);
            }
        }
        else
        {
            brush.Color = preDialog;
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
