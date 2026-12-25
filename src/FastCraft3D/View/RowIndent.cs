using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FastCraft3D.View;

/// <summary>How far in a row of the objects list begins, from how many assemblies it stands in.</summary>
public sealed class RowIndent : IValueConverter
{
    private const double Step = 18;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new Thickness(value is int depth ? depth * Step : 0, 0, 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
