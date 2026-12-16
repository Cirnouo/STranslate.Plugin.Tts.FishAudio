using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace STranslate.Plugin.Tts.FishAudio.Converter;

internal sealed class ModelNoticeConverter : IMultiValueConverter
{
    // The localized format, accepted model and optional card title can change independently.
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values switch
        {
            [string format, string model, string setting] => string.Format(culture, format, model, setting),
            [string format, string model] => string.Format(culture, format, model),
            _ => DependencyProperty.UnsetValue,
        };

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
