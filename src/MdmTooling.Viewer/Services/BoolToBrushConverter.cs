using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace MdmTooling.Viewer.Services;

public class BoolToBrushConverter : IValueConverter
{
    public Brush True { get; set; } = Brushes.SeaGreen;
    public Brush False { get; set; } = Brushes.Crimson;

    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? True : False;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
