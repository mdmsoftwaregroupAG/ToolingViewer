using CommunityToolkit.Mvvm.ComponentModel;

namespace MdmTooling.Viewer.ViewModels;

/// Layer-Eintrag im Layer-Dropdown des Component-Viewers.
public partial class DxfLayerToggle : ObservableObject
{
    public string Name { get; init; } = "";
    [ObservableProperty] private bool isVisible = true;
}
