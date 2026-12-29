using System.Globalization;
using System.Windows.Data;

namespace FastCraft3D.View;

/// <summary>
/// In the app's language, for a box that can be typed in. <see cref="Lang"/> changes labels where they are
/// drawn, but leaves a text box alone, as what is in one is somebody's own - so the scale stood there as
/// "1 (full size)" in every language. What is read back is left as it is: the number in front is all of it.
/// </summary>
public sealed class SaidConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        string text => Lang.Of(text),
        IEnumerable<string> list => list.Select(Lang.Of).ToList(),
        _ => value
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}
