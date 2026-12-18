using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using SettingsCard = iNKORE.UI.WPF.Modern.Controls.SettingsCard;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class AccountValidationLayoutSuite
{
    internal static async Task RunAsync()
    {
        foreach (var dark in new[] { false, true })
            foreach (var locale in UiLocales.All)
                await RunOnStaThreadAsync(() => CheckFeedbackAsync(dark, locale));
    }

    private static async Task CheckFeedbackAsync(bool dark, string locale)
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (_, _, _) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(12345));
            return Task.FromResult("{\"credit\":\"0\"}");
        };
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings,
            null, null, creditTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme =
            dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute),
        });
        var card = (SettingsCard)view.FindName("ValidationCard");
        var validate = (Button)view.FindName("ValidateButton");
        var feedback = (WrapPanel)view.FindName("ValidationFeedback");
        var success = (TextBlock)((Border)feedback.Children[0]).Child;
        var latency = (TextBlock)view.FindName("ValidationLatency");
        SettingsLayoutSuite.Layout(view, 600);
        AssertEqual(Visibility.Collapsed, feedback.Visibility, "Validation feedback starts hidden");
        AssertEqual(true, ReferenceEquals(vm.RefreshCreditCommand, validate.Command), "The button invokes the manual credit check");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        foreach (var width in new[] { 600d, 320d })
        {
            SettingsLayoutSuite.Layout(view, width);
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            SettingsLayoutSuite.Layout(view, width);
            AssertEqual(true, ((FrameworkElement)card.HeaderIcon).ActualWidth > 0, "Show the check circle");
            AssertEqual(Visibility.Visible, feedback.Visibility, "Both results share one visible panel");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Success"), success.Text, "Use the localized success text");
            AssertEqual("12345 ms", latency.Text, "Use the measured latency");
            AssertEqual(((SolidColorBrush)view.FindResource("SystemFillColorSuccessBrush")).Color,
                ((SolidColorBrush)success.Foreground).Color, "Slow checks still show a success color");
            AssertEqual("#FFF44336", ((SolidColorBrush)latency.Foreground).Color.ToString(), "Keep the latency color independent");
            AssertEqual(true, validate.TranslatePoint(new Point(), card).Y > ((StackPanel)card.Description).TranslatePoint(new Point(), card).Y,
                "Validation belongs under the explanation");
            foreach (var label in new FrameworkElement[] { validate, success, latency })
            {
                var start = label.TranslatePoint(new Point(), card);
                AssertEqual(true, label.ActualWidth > 0 && start.X >= 0 && start.X + label.ActualWidth <= card.ActualWidth + 1,
                    $"Validation content must fit at {width} DIP");
            }
            if (width == 600 || locale is "zh-cn" or "zh-tw")
            {
                var result = success.TranslatePoint(new Point(0, success.ActualHeight / 2), validate);
                var duration = latency.TranslatePoint(new Point(0, latency.ActualHeight / 2), validate);
                AssertEqual(true, result.X >= validate.ActualWidth && duration.X >= result.X + success.ActualWidth,
                    $"{locale}/{width}: success and elapsed time must follow the button in order");
                AssertEqual(true, Math.Abs(result.Y - validate.ActualHeight / 2) <= 1 && Math.Abs(result.Y - duration.Y) <= 1,
                    $"{locale}/{width}: button, success and elapsed time must be centered on the same row");
            }
        }
        clock.Advance(TimeSpan.FromSeconds(4));
        SettingsLayoutSuite.Layout(view, 320);
        AssertEqual(Visibility.Collapsed, feedback.Visibility, "Both results disappear in the same layout pass");
        AssertEqual("0", vm.UserCredit, "Keep the balance after hiding feedback");
    }
}
