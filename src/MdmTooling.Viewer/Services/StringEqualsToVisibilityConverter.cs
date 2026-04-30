using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MdmTooling.Viewer.Services;

/// Workspace-Switcher: Visibility=Visible wenn `value` (string) gleich
/// `parameter` (string) ist, sonst Collapsed. Wird auf alle Workspace-Grids
/// gebunden, sodass nur eines zur Zeit sichtbar ist.
public sealed class StringEqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var v = value?.ToString() ?? "";
        var p = parameter?.ToString() ?? "";
        return string.Equals(v, p, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
