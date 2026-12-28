using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace OpenDriverUpdater.App.Converters;

public sealed class StringToVisibilityConverter : IValueConverter
{
    public bool IsInverted { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var visible = value is string text && !string.IsNullOrWhiteSpace(text);
        if (IsInverted) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
