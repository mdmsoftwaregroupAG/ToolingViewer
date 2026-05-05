using System.Windows;
using System.Windows.Controls;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Views;

/// Modaler Dialog fuer die Werkstoff-Auswahl aus der MDM-Material-Bibliothek.
/// Tree links (3-stufige Hierarchie aus MaterialGroup1/2/3), Tabelle rechts
/// mit Suchfeld. <see cref="DialogResult"/> = true bei OK, Result kommt
/// dann aus <see cref="MaterialPickerVm.SelectedMaterial"/>.
public partial class MaterialPickerWindow : Window
{
    public MaterialPickerVm Vm { get; }

    public MaterialPickerWindow(MaterialPickerVm vm)
    {
        InitializeComponent();
        Vm = vm;
        DataContext = vm;
    }

    /// Convenience: Dialog oeffnen + Result zurueckgeben. Synchron-API
    /// wartet auf den asynchronen Initial-Load (Tree + Material-Liste).
    public static async Task<ComponentTechnoRepository.MaterialDetail?> PickAsync(
        Func<MdmDbContext> dbFactory, Window? owner = null)
    {
        var vm = new MaterialPickerVm(dbFactory);
        await vm.LoadAsync();
        var dlg = new MaterialPickerWindow(vm) { Owner = owner };
        return dlg.ShowDialog() == true ? vm.SelectedMaterial : null;
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        Vm.SelectedNode = e.NewValue as MaterialNodeVm;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedMaterial is null) return;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Vm.SelectedMaterial is null) return;
        DialogResult = true;
        Close();
    }
}
