using System.Globalization;
using System.Windows.Data;

namespace STranslate.Plugin.Tts.FishAudio.Converter;

// The surrounding text and spaces belong to the translated sentence. The
// placeholder can begin the sentence, including in Japanese and Korean.
internal sealed class LinkTextPartConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string sentence) return "";
        var at = sentence.IndexOf("{0}", StringComparison.Ordinal);
        if (at < 0) return "";
        return parameter is "After" ? sentence[(at + 3)..] : sentence[..at];
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
