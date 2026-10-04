using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace ScribeLite;

/// <summary>
/// Converts bool to Visibility, or to an inverted bool when the target is a bool
/// (for example IsEnabled with ConverterParameter=inv).
/// </summary>
public sealed class BoolToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool b = value is bool v && v;
        if (parameter as string == "inv") b = !b;

        if (targetType == typeof(bool)) return b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value switch
        {
            Visibility vis => vis == Visibility.Visible,
            bool b => b,
            _ => false,
        };
}
