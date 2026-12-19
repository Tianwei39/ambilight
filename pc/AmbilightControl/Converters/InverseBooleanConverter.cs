using System.Globalization;
using System.Windows.Data;

namespace AmbilightControl.Converters;

/// <summary>布尔取反，用于“未连接时可用”的控件状态。</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool flag ? !flag : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool flag ? !flag : false;
}
