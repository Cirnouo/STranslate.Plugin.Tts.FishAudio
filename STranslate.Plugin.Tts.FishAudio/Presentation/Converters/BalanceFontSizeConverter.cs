using System.Globalization;
using System.Windows.Data;

namespace STranslate.Plugin.Tts.FishAudio.Converter;

public sealed class BalanceFontSizeConverter : IValueConverter
{
    // The native SettingsCard moves its content below the header under 476 DIP.
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is double width && width is > 0 and < 476 ? 23d : 21d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
