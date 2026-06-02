using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MdmTooling.Viewer.Services;

/// <see cref="bool"/> → <see cref="Visibility"/> mit invertierter Logik
/// (true=Collapsed, false=Visible). Ergaenzt den Standard-WPF-
/// <see cref="BooleanToVisibilityConverter"/> der NICHT invertierbar ist
/// (kein <c>ConverterParameter</c>-Pfad).
///
/// Genutzt in der Filter-Sektion der Komponenten-Bibliothek um z.B. den
/// "(keine Bemaßungsskizze)"-Hint einzublenden wenn <c>HasDiagram=false</c>
/// ist — komplementaer zum Image, das bei <c>HasDiagram=true</c> angezeigt wird.
public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility v && v != Visibility.Visible;
}
