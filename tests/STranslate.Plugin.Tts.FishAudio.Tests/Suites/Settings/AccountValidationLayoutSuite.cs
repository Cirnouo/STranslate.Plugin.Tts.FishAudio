using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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

    private static void CheckBalance(FrameworkElement view, SettingsViewModel vm)
    {
        var card = (SettingsCard)view.FindName("AccountInfoCard");
        var amount = (TextBlock)view.FindName("CreditValue");
        var placeholder = (TextBlock)view.FindName("CreditPlaceholder");
        SettingsLayoutSuite.Layout(view);
        var label = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_AccountInfo"), card.Header, "Localize the account title");
        AssertEqual(Visibility.Visible, placeholder.Visibility, "An unchecked balance has a placeholder");
        AssertEqual(true, placeholder.Text.StartsWith(label, StringComparison.Ordinal), "Identify the missing balance");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_NotLoaded"), placeholder.Text[label.Length..].Trim(),
            "Show the localized placeholder without a currency symbol");
        AssertEqual(Visibility.Collapsed, amount.Visibility, "Do not imply zero before a balance arrives");

        vm.UserCredit = "24.46082500";
        foreach (var width in new[] { 600d, 320d, 475d, 476d })
        {
            SettingsLayoutSuite.Layout(view, width);
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            SettingsLayoutSuite.Layout(view, width);
            var header = AvatarPreviewSuite.Visuals(card).OfType<TextBlock>().First(block => block.Text == card.Header?.ToString());
            var title = header.TranslatePoint(new Point(), card);
            var value = amount.TranslatePoint(new Point(), card);
            AssertEqual(Visibility.Collapsed, placeholder.Visibility, "A balance replaces the placeholder");
            AssertEqual(Visibility.Visible, amount.Visibility, "The amount is visible");
            AssertEqual(true, amount.Text.StartsWith(label, StringComparison.Ordinal), "The localized balance label precedes the amount");
            AssertEqual("$24.46082500", amount.Text[label.Length..].Trim(), "Prefix the unmodified amount with a dollar sign");
            var caption = amount.Inlines.OfType<Run>().First();
            var currency = amount.Inlines.OfType<Run>().Single(run => run.Text.Trim() == "$");
            AssertEqual(true, caption.FontSize < currency.FontSize && currency.FontSize < amount.FontSize,
                "Keep the label and currency smaller than the digits");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_Currency"), amount.ToolTip, "Localize the currency on hover");
            AssertEqual(true, amount.FontSize > header.FontSize && amount.FontSize > placeholder.FontSize, "Emphasize the amount");
            AssertEqual(width >= 476 ? 21d : 23d, amount.FontSize, $"Use the larger amount on the wrapped row at {width} DIP");
            AssertEqual(true, value.X >= 0 && value.X + amount.ActualWidth <= card.ActualWidth + 1, $"Balance fits at {width} DIP");
            if (width >= 476)
                AssertEqual(true, value.X > card.ActualWidth / 2 && value.Y < title.Y + header.ActualHeight,
                    $"Balance shares the title row on the right at {width} DIP");
            else
                AssertEqual(true, value.Y >= title.Y + header.ActualHeight && Math.Abs(value.X - title.X) <= 1,
                    $"Balance sits below the title at {width} DIP");
        }
        vm.UserCredit = "";
    }

    private static async Task CheckFeedbackAsync(bool dark, string locale)
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"0\"}";
        using var vm = new SettingsViewModel(CreateContext(new TestSnackbar(), settings, service), settings,
            null, null, creditTimeProvider: clock);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme =
            dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute),
        });
        CheckBalance(view, vm);
        var card = (SettingsCard)view.FindName("ValidationCard");
        var validate = (Button)view.FindName("ValidateButton");
        var feedback = (Border)view.FindName("ValidationSuccess");
        var failure = (Border)view.FindName("ValidationFailure");
        var voice = (FrameworkElement)view.FindName("VoiceSection");
        var success = (TextBlock)feedback.Child;
        AssertEqual(null, view.FindName("ValidationLatency"), "No request timing is displayed");

        (double Top, double Height, Point Button, double NextSection) Measure(double width)
        {
            SettingsLayoutSuite.Layout(view, width);
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            SettingsLayoutSuite.Layout(view, width);
            return (card.TranslatePoint(new Point(), view).Y, card.ActualHeight,
                validate.TranslatePoint(new Point(), view), voice.TranslatePoint(new Point(), view).Y);
        }

        var baseline = new[] { 600d, 320d }.ToDictionary(width => width, Measure);
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Validation feedback starts hidden");
        AssertEqual(Visibility.Hidden, failure.Visibility, "No error before validation");
        AssertEqual(true, ReferenceEquals(vm.RefreshCreditCommand, validate.Command), "The button invokes the manual credit check");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: success must keep the card, button and next group in place");
            AssertEqual(true, ((FrameworkElement)card.HeaderIcon).ActualWidth > 0, "Show the check circle");
            AssertEqual(Visibility.Visible, feedback.Visibility, "Successful validation shows the result");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Success"), success.Text, "Use the localized success text");
            AssertEqual(((SolidColorBrush)view.FindResource("SystemFillColorSuccessBrush")).Color,
                ((SolidColorBrush)success.Foreground).Color, "Use the theme success color");
            AssertEqual(true, validate.TranslatePoint(new Point(), card).Y > ((StackPanel)card.Description).TranslatePoint(new Point(), card).Y,
                "Validation belongs under the explanation");
            foreach (var label in new FrameworkElement[] { validate, success })
            {
                var start = label.TranslatePoint(new Point(), card);
                AssertEqual(true, label.ActualWidth > 0 && start.X >= 0 && start.X + label.ActualWidth <= card.ActualWidth + 1,
                    $"Validation content must fit at {width} DIP");
            }
            if (width == 600 || locale is "zh-cn" or "zh-tw")
            {
                var result = success.TranslatePoint(new Point(0, success.ActualHeight / 2), validate);
                AssertEqual(true, result.X >= validate.ActualWidth,
                    $"{locale}/{width}: success must follow the button");
                AssertEqual(true, Math.Abs(result.Y - validate.ActualHeight / 2) <= 1,
                    $"{locale}/{width}: button and success must be centered on the same row");
            }
        }
        clock.Advance(TimeSpan.FromSeconds(4));
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: hiding success must not move the layout");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Success disappears after four seconds");
        var amount = (TextBlock)view.FindName("CreditValue");
        AssertEqual(true, amount.Text.EndsWith("$0", StringComparison.Ordinal), "Keep a real zero balance after hiding feedback");
        vm.UserCredit = "0.00";
        SettingsLayoutSuite.Layout(view, 320);
        AssertEqual(true, amount.Text.EndsWith("$0.00", StringComparison.Ordinal), "Preserve the precision of zero balances");
        AssertEqual(Visibility.Visible, amount.Visibility, "Zero is a known balance");
        AssertEqual(Visibility.Collapsed, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "Zero replaces the placeholder");

        http.GetResponseJson = "{}";
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: failure must not move the layout");
            AssertEqual(Visibility.Visible, failure.Visibility, "An invalid response shows the error");
            AssertEqual(Visibility.Hidden, feedback.Visibility, "Never overlap the two messages");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Error"), ((TextBlock)failure.Child).Text,
                "Use the localized error text");
            var start = failure.TranslatePoint(new Point(), card);
            AssertEqual(true, start.X >= 0 && start.X + failure.ActualWidth <= card.ActualWidth + 1,
                $"{locale}/{width}: error must fit the card");
        }
        vm.ApiKey = "";
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: clearing the error must not move the layout");
        AssertEqual(Visibility.Hidden, failure.Visibility, "Editing the key clears the error");
        AssertEqual(Visibility.Visible, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "A different key needs a fresh balance");
    }
}
