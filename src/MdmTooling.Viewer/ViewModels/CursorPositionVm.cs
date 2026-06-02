using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MdmTooling.Viewer.ViewModels;

/// Aktuelle Maus-Welt-Position im 3D-Viewport — angezeigt in der globalen
/// StatusBar. Wird vom <see cref="Behaviors.CursorWorldPositionTracker"/>
/// gefuettert (eine VM-Instanz, mehrere Viewports schreiben rein; das
/// letzte MouseMove gewinnt, MouseLeave invalidiert).
public partial class CursorPositionVm : ObservableObject
{
    [ObservableProperty] private double x;
    [ObservableProperty] private double y;
    [ObservableProperty] private double z;
    [ObservableProperty] private bool isValid;

    /// Formatiert als <c>"X 74.379  Y -13.679  Z 0.000"</c> — leerer
    /// String wenn die Maus ausserhalb eines Viewports ist.
    public string Display => IsValid
        ? $"X {X.ToString("F3", CultureInfo.InvariantCulture)}  Y {Y.ToString("F3", CultureInfo.InvariantCulture)}  Z {Z.ToString("F3", CultureInfo.InvariantCulture)}"
        : "";

    partial void OnXChanged(double v) => OnPropertyChanged(nameof(Display));
    partial void OnYChanged(double v) => OnPropertyChanged(nameof(Display));
    partial void OnZChanged(double v) => OnPropertyChanged(nameof(Display));
    partial void OnIsValidChanged(bool v) => OnPropertyChanged(nameof(Display));
}
