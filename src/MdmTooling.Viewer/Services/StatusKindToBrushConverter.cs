using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using MdmTooling.Viewer.ViewModels;

namespace MdmTooling.Viewer.Services;

/// Mapped <see cref="StatusKind"/> auf eine UI-Brush. Genutzt vom Status-
/// Banner im Eigenschaften-Tab — Info=grau, Success=gruen, Warning=gelb,
/// Error=rot. ConverterParameter "fg"/"bg" steuert ob Foreground- oder
/// Background-Brush gewollt ist (gleiche Farbfamilie, anderes Saturation).
public class StatusKindToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isBackground = (parameter as string)?.Equals("bg", StringComparison.OrdinalIgnoreCase) == true;
        return value switch
        {
            StatusKind.Success when isBackground => new SolidColorBrush(Color.FromRgb(0xE6, 0xF7, 0xEC)), // grün-pastell
            StatusKind.Success                    => new SolidColorBrush(Color.FromRgb(0x1F, 0x7A, 0x3D)),
            StatusKind.Warning when isBackground => new SolidColorBrush(Color.FromRgb(0xFF, 0xF6, 0xE0)), // amber-pastell
            StatusKind.Warning                    => new SolidColorBrush(Color.FromRgb(0xA0, 0x6A, 0x00)),
            StatusKind.Error   when isBackground => new SolidColorBrush(Color.FromRgb(0xFC, 0xE6, 0xE6)), // rot-pastell
            StatusKind.Error                      => new SolidColorBrush(Color.FromRgb(0xB3, 0x1F, 0x1F)),
            _                  when isBackground => new SolidColorBrush(Color.FromRgb(0xF1, 0xF4, 0xF7)), // info / neutral
            _                                     => new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
        };
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
