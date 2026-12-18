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

    private static string DisplayText(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;

    private static void CheckBalance(FrameworkElement view, SettingsViewModel vm)
    {
        var card = (SettingsCard)view.FindName("AccountInfoCard");
        var amount = (TextBlock)view.FindName("CreditValue");
        var placeholder = (TextBlock)view.FindName("CreditPlaceholder");
        SettingsLayoutSuite.Layout(view);
        var label = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_AccountInfo"), card.Header, "Localize the account title");
        AssertEqual(Visibility.Visible, placeholder.Visibility, "An unchecked balance has a placeholder");
        var notLoaded = view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_NotLoaded");
        AssertEqual($"{label}\u2002{notLoaded}", DisplayText(placeholder),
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
            AssertEqual($"{label}\u2002$24.46082500", DisplayText(amount), "Separate the localized label from the full dollar amount");
            var caption = amount.Inlines.OfType<Run>().First();
            var currency = amount.Inlines.OfType<Run>().Single(run => run.Text.Trim() == "$");
            var digits = amount.Inlines.OfType<Run>().Last();
            AssertEqual(12d, caption.FontSize, "Use the small balance label");
            AssertEqual(14d, currency.FontSize, "Keep the dollar sign smaller than the digits");
            AssertEqual(FontWeights.Normal, currency.FontWeight, "Use regular weight for the dollar sign");
            AssertEqual(18d, digits.FontSize, $"Use the same balance size at {width} DIP");
            AssertEqual(FontWeights.Normal, digits.FontWeight, $"Use regular weight for the balance at {width} DIP");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_Currency"), amount.ToolTip, "Localize the currency on hover");
            AssertEqual(true, amount.FontSize > header.FontSize && amount.FontSize > placeholder.FontSize, "Emphasize the amount");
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

    private static Rect Bounds(FrameworkElement element, FrameworkElement parent) =>
        element.TransformToAncestor(parent).TransformBounds(new Rect(element.RenderSize));

    private static void CheckPlacement(SettingsCard card, Button validate, Border result, string locale, double width)
    {
        var description = Bounds((FrameworkElement)card.Description, card);
        var button = Bounds(validate, card);
        var message = Bounds(result, card);
        var context = $"{locale}/{width}: button {button}, result {message}, description {description}";
        foreach (var area in new[] { button, message, description })
        {
            AssertEqual(true, area.Width > 0 && area.Height > 0 && area.Left >= 0 && area.Top >= 0 &&
                area.Right <= card.ActualWidth + 1 && area.Bottom <= card.ActualHeight + 1, $"Content fits the card. {context}");
        }
        AssertEqual(true, Math.Abs(button.Top + button.Height / 2 - message.Top - message.Height / 2) <= 1,
            $"Center the result beside the button. {context}");
        if (width >= 476)
        {
            var icon = Bounds((FrameworkElement)card.HeaderIcon, card);
            AssertEqual(true, description.Right <= message.Left + 1 && message.Right < button.Left,
                $"Place the result between the description and the button. {context}");
            AssertEqual(true, Math.Abs(button.Top + button.Height / 2 - icon.Top - icon.Height / 2) <= 1,
                $"Align the button with the icon {icon}. {context}");
        }
        else
        {
            AssertEqual(true, button.Top >= description.Bottom && Math.Abs(button.Left - description.Left) <= 1 &&
                button.Right < message.Left, $"Place the button under the description with the result on its right. {context}");
        }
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
        var account = (SettingsCard)view.FindName("AccountInfoCard");
        var key = (SettingsCard)view.FindName("ApiKeyCard");
        var amount = (TextBlock)view.FindName("CreditValue");
        var input = (PasswordBox)view.FindName("ApiKeyInput");
        var card = (SettingsCard)view.FindName("ValidationCard");
        var validate = (Button)view.FindName("ValidateButton");
        var feedback = (Border)view.FindName("ValidationSuccess");
        var failure = (Border)view.FindName("ValidationFailure");
        var voice = (FrameworkElement)view.FindName("VoiceSection");
        var success = (TextBlock)feedback.Child;
        AssertEqual(null, view.FindName("ValidationLatency"), "No request timing is displayed");

        (Rect Card, Rect Button, double NextSection) Measure(double width)
        {
            SettingsLayoutSuite.Layout(view, width);
            account.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            key.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            SettingsLayoutSuite.Layout(view, width);
            return (Bounds(card, view), Bounds(validate, view), voice.TranslatePoint(new Point(), view).Y);
        }

        var baseline = new[] { 600d, 320d, 475d, 476d }.ToDictionary(width => width, Measure);
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Validation feedback starts hidden");
        AssertEqual(Visibility.Hidden, failure.Visibility, "No error before validation");
        AssertEqual(true, ReferenceEquals(vm.RefreshCreditCommand, validate.Command), "The button invokes the manual credit check");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: success must keep the card, button and next group in place");
            AssertEqual(true, DisplayText(amount).EndsWith("$0", StringComparison.Ordinal), "Show the balance for the checked key");
            AssertEqual(true, ((FrameworkElement)card.HeaderIcon).ActualWidth > 0, "Show the check circle");
            AssertEqual(Visibility.Visible, feedback.Visibility, "Successful validation shows the result");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Success"), success.Text, "Use the localized success text");
            AssertEqual(((SolidColorBrush)view.FindResource("SystemFillColorSuccessBrush")).Color,
                ((SolidColorBrush)success.Foreground).Color, "Use the theme success color");
            CheckPlacement(card, validate, feedback, locale, width);
            if (width >= 476)
            {
                var edge = Bounds(validate, view).Right;
                AssertEqual(true, Math.Abs(edge - Bounds(input, view).Right) <= 1 && Math.Abs(edge - Bounds(amount, view).Right) <= 1,
                    $"{locale}/{width}: right edges of button ({edge}), input ({Bounds(input, view).Right}) and amount ({Bounds(amount, view).Right}) align");
            }
        }
        clock.Advance(TimeSpan.FromSeconds(4));
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: hiding success must not move the layout");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Success disappears after four seconds");
        AssertEqual(true, DisplayText(amount).EndsWith("$0", StringComparison.Ordinal), "Keep a real zero balance after hiding feedback");
        vm.UserCredit = "0.00";
        SettingsLayoutSuite.Layout(view, 320);
        AssertEqual(true, DisplayText(amount).EndsWith("$0.00", StringComparison.Ordinal), "Preserve the precision of zero balances");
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
            CheckPlacement(card, validate, failure, locale, width);
        }
        vm.ApiKey = "";
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: clearing the error must not move the layout");
        AssertEqual(Visibility.Hidden, failure.Visibility, "Editing the key clears the error");
        AssertEqual(Visibility.Visible, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "A different key needs a fresh balance");
    }
}
