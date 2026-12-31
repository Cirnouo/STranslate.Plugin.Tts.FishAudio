using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using SettingsCard = iNKORE.UI.WPF.Modern.Controls.SettingsCard;
using static AccountRequestFixture;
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

    internal static async Task NarrowHostAsync()
    {
        foreach (var nested in new[] { false, true })
            await RunOnStaThreadAsync(() => CheckNarrowHostAsync(nested));
    }

    private static string DisplayText(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;

    private static void CheckBalance(FrameworkElement view, SettingsViewModel vm)
    {
        var card = (SettingsCard)view.FindName("AccountInfoCard");
        var amount = (TextBlock)view.FindName("CreditValue");
        var placeholder = (TextBlock)view.FindName("CreditPlaceholder");
        var refresh = (Button)view.FindName("RefreshCreditButton");
        SettingsLayoutSuite.Layout(view);
        var label = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_AccountInfo"), card.Header, "Localize the account title");
        AssertEqual(Visibility.Visible, placeholder.Visibility, "An unchecked balance has a placeholder");
        AssertEqual(Visibility.Collapsed, ((FrameworkElement)card.Description).Visibility,
            "An unchecked balance needs no permission instructions");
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
            AssertEqual(Visibility.Hidden, placeholder.Visibility, "Reserve the localized placeholder width behind the balance");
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
            var refreshBounds = Bounds(refresh, card);
            AssertEqual(true, value.X + amount.ActualWidth <= refreshBounds.Left + .1 && refreshBounds.Right <= card.ActualWidth + 1,
                $"The refresh icon stays after the amount and inside the card at {width} DIP");
            if (width >= 476)
                AssertEqual(true, value.X > title.X + header.ActualWidth && value.Y < title.Y + header.ActualHeight + ((FrameworkElement)card.Description).ActualHeight,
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
            var title = AvatarPreviewSuite.Visuals(card).OfType<TextBlock>()
                .Single(block => block.Name == "ValidationTitle");
            AssertEqual(true, Math.Abs(button.Left - Bounds(title, card).Left) <= 1, $"Align the button with the title. {context}");
            AssertEqual(true, button.Top >= description.Bottom && Math.Abs(button.Left - description.Left) <= 1 &&
                button.Right < message.Left, $"Place the button under the description with the result on its right. {context}");
        }
    }

    private static async Task CheckNarrowHostAsync(bool nested)
    {
        using var network = OverrideNetworkAvailability(true);
        var clock = new ManualStreamingTimeProvider();
        var settings = new Settings { ApiKey = AppliedKey };
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = ScopedWithBilling;
        using var vm = new SettingsViewModel(CreateContext(new TestSnackbar(), settings, service), settings,
            null, null, creditTimeProvider: clock);
        var slot = new ContentControl { Margin = new Thickness(0, 0, 20, 0) };
        var scroll = new iNKORE.UI.WPF.Modern.Controls.ScrollViewerEx
        {
            Content = slot, Margin = new Thickness(0, 0, -20, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var host = new Grid { Width = 400, Height = 480, Children = { scroll } };
        SettingsLayoutSuite.ApplyTheme(host);
        host.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(FindRepoFile("STranslate.Plugin.Tts.FishAudio/Languages/zh-cn.xaml"), UriKind.Absolute),
        });
        using var source = new HwndSource(new HwndSourceParameters("Narrow account settings")
        {
            Width = 800, Height = 600, WindowStyle = unchecked((int)0x80000000),
        });
        try
        {
            // The host opens the narrow settings column before the selected service supplies its view.
            source.RootVisual = host;
            SettingsLayoutSuite.Layout(host, host.Width);
            var view = new STranslate.Plugin.Tts.FishAudio.View.SettingsView { DataContext = vm };
            var card = (SettingsCard)view.FindName("ValidationCard");
            var button = (Button)view.FindName("ValidateButton");
            var feedback = (Border)view.FindName("ValidationSuccess");
            if (nested)
            {
                // An extra content presenter has no knowledge of the outer card's wrapped row.
                var actions = card.Content;
                card.Content = null;
                card.Content = new ContentPresenter { Content = actions };
            }
            slot.Content = view;
            // Realize the presenter's child before scaling. On a system-DPI-aware host,
            // visuals added after SetRootDpi can keep the desktop scale.
            host.UpdateLayout();
            AssertEqual(true, host.IsAncestorOf(button), "Attach the validation button before injecting root DPI");
            VisualTreeHelper.SetRootDpi(host, new DpiScale(1.25, 1.25));

            Rect Layout(double width, Visibility expected)
            {
                host.Width = width;
                SettingsLayoutSuite.Layout(host, width);
                AssertEqual(true, card.IsLoaded && button.IsLoaded, "Use the host's real Loaded event");
                var dpi = VisualTreeHelper.GetDpi(button);
                AssertEqual(1.25, dpi.DpiScaleX, "Exercise the injected horizontal scale");
                AssertEqual(1.25, dpi.DpiScaleY, "Exercise the injected vertical scale");
                AssertEqual(expected, feedback.Visibility, "Verify both empty and occupied feedback space");
                AssertEqual(width >= 476, card.ActualWidth >= 476, "Exercise both native layout states");
                CheckPlacement(card, button, feedback, "zh-cn", card.ActualWidth);
                return Bounds(button, card);
            }

            var initial = Layout(400, Visibility.Hidden);
            AssertEqual(true, card.ActualWidth >= 286, "The initial narrow layout retains the header icon");
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(initial, Layout(400, Visibility.Visible), "Showing feedback must not push the button right");
            clock.Advance(TimeSpan.FromSeconds(4));
            AssertEqual(initial, Layout(400, Visibility.Hidden), "The timer must leave the button aligned");
            Layout(600, Visibility.Hidden);
            Layout(280, Visibility.Hidden);
            AssertEqual(true, card.ActualWidth < 286, "Also exercise the narrow layout without the icon");
            AssertEqual(initial, Layout(400, Visibility.Hidden), "Resizing must restore the original button bounds");
        }
        finally { source.RootVisual = null; }
    }

    private static async Task CheckFeedbackAsync(bool dark, string locale)
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = ScopedWithBilling;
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
        // Compare the original and cleared geometry under the same native DPI,
        // font metrics and Loaded lifetime as the interactive permission popover.
        using var source = new HwndSource(new HwndSourceParameters("Billing instructions")
        {
            Width = 840, Height = 1500, PositionX = 32, PositionY = 32, WindowStyle = unchecked((int)0x80000000),
        });
        source.RootVisual = view;
        void Idle() => view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Idle();
        var account = (SettingsCard)view.FindName("AccountInfoCard");
        var key = (SettingsCard)view.FindName("ApiKeyCard");
        var amount = (TextBlock)view.FindName("CreditValue");
        var input = (PasswordBox)view.FindName("ApiKeyInput");
        var card = (SettingsCard)view.FindName("ValidationCard");
        var validate = (Button)view.FindName("ValidateButton");
        var refresh = (Button)view.FindName("RefreshCreditButton");
        AssertEqual(true, ReferenceEquals(vm.RefreshCreditCommand, refresh.Command), "The balance has an independent command");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_Refresh"), refresh.ToolTip,
            "The refresh icon has a localized hint");
        var feedback = (Border)view.FindName("ValidationSuccess");
        var failure = (Border)view.FindName("ValidationFailure");
        var voice = (FrameworkElement)view.FindName("VoiceSection");
        var unverified = (Border)view.FindName("ValidationUnverified");
        static TextBlock StatusText(Border border) => ((DockPanel)border.Child).Children.OfType<TextBlock>().Single();
        var success = StatusText(feedback);
        AssertEqual(null, view.FindName("ValidationLatency"), "No request timing is displayed");

        (Rect Card, Rect Button, double NextSection) Measure(double width)
        {
            view.Width = width;
            SettingsLayoutSuite.Layout(view, width);
            account.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            key.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            SettingsLayoutSuite.Layout(view, width);
            return (Bounds(card, view), Bounds(validate, view), voice.TranslatePoint(new Point(), view).Y);
        }

        var permissions = (Border)view.FindName("PermissionSummary");
        var speech = (Border)view.FindName("SpeechPermission");
        var wallet = (Border)view.FindName("BalancePermission");
        var speechState = (TextBlock)view.FindName("SpeechStatus");
        var walletState = (TextBlock)view.FindName("BalanceStatus");
        var speechRole = (TextBlock)view.FindName("SpeechRequirement");
        var walletRole = (TextBlock)view.FindName("BalanceRequirement");
        var speechMark = (UIElement)view.FindName("SpeechMark");
        var walletMark = (UIElement)view.FindName("BalanceMark");
        var required = view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Required");
        var optional = view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Optional");
        var granted = view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Granted");
        var missing = view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Missing");
        var unknown = view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Unknown");
        var baseline = new[] { 600d, 320d, 475d, 476d }.ToDictionary(width => width, Measure);
        AssertEqual(null, view.FindName("PermissionsToggle"), "No extra action is needed to view permission results");
        AssertEqual(Visibility.Collapsed, permissions.Visibility, "No summary before manual validation");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Validation feedback starts hidden");
        AssertEqual(Visibility.Hidden, failure.Visibility, "No error before validation");
        AssertEqual(true, ReferenceEquals(vm.ValidateApiKeyCommand, validate.Command), "The button verifies only the key");
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(SelfUrl, http.GetUrls.Single(), "Validation never queries balance");
        AssertEqual("", vm.UserCredit, "Verification leaves the wallet untouched");
        var checkedLayout = baseline.Keys.ToDictionary(width => width, Measure);
        foreach (var (width, geometry) in baseline)
        {
            var current = checkedLayout[width];
            var shift = current.NextSection - geometry.NextSection;
            AssertEqual(true, shift > 0, "The key card grows once to show the permissions");
            AssertEqual(Rect.Offset(geometry.Card, 0, shift), current.Card, "The validation card moves with the following section");
            AssertEqual(Rect.Offset(geometry.Button, 0, shift), current.Button, "The button stays fixed within the validation card");
        }
        http.GetResponseJson = """{"credit":"0"}""";
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(WalletUrl, http.LastGetUrl, "The icon requests the balance");
        foreach (var (width, geometry) in checkedLayout)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: a short wallet result must not move the layout");
            AssertEqual(Visibility.Visible, permissions.Visibility, "Permission details appear automatically");
            AssertEqual(true, permissions.IsVisible, "The key footer is visible after validation");
            var footer = Bounds(permissions, view);
            AssertEqual(true, ReferenceEquals(key.Parent, permissions.Parent) && !ReferenceEquals(card.Parent, permissions.Parent)
                && footer.Top >= Bounds(key, view).Bottom - 1 && footer.Bottom <= geometry.Card.Top,
                $"{locale}/{width}: permissions sit below the input inside the key card, before validation");
            var left = Bounds(speech, permissions);
            var right = Bounds(wallet, permissions);
            var sameRow = Math.Abs(left.Top - right.Top) <= 1;
            AssertEqual(true, left.Width > 0 && right.Width > 0 && (sameRow ? left.Right <= right.Left : left.Bottom <= right.Top)
                && Bounds(speech, view).Left >= 0 && Bounds(wallet, view).Right <= view.ActualWidth + 1,
                $"{locale}/{width}: both badges fit without overlapping");
            if (locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                AssertEqual(true, sameRow, $"{locale}/{width}: both Chinese badges share one row ({left}, {right})");
            AssertEqual(granted, speechState.Text, "Speech shows its grant in text");
            AssertEqual(granted, walletState.Text, "Balance shows its grant in text");
            foreach (var text in new[] { speechState, speechRole, walletState, walletRole,
                (TextBlock)view.FindName("SpeechLabel"), (TextBlock)view.FindName("BalanceLabel") })
            {
                var bounds = Bounds(text, view);
                AssertEqual(true, text.IsVisible && text.TextTrimming == TextTrimming.None && bounds.Width > 0
                    && bounds.Left >= 0 && bounds.Right <= view.ActualWidth + 1,
                    $"{locale}/{width}: {text.Name} stays visible, including on narrow cards");
            }
            AssertEqual(required, speechRole.Text, "Speech is required at every width");
            AssertEqual(optional, walletRole.Text, "Balance is optional at every width");
            AssertEqual(true, speechRole.Visibility == Visibility.Visible && walletRole.Visibility == Visibility.Visible
                && speechRole.ActualWidth > 0 && walletRole.ActualWidth > 0, "Neither requirement disappears in narrow settings");
            AssertEqual(granted, AutomationProperties.GetItemStatus(speechMark), "Speech access is granted");
            AssertEqual(granted, AutomationProperties.GetItemStatus(walletMark), "Billing access is granted");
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
                AssertEqual(true, Math.Abs(edge - Bounds(input, view).Right) <= 1 && Math.Abs(edge - Bounds(refresh, view).Right) <= 1 && Bounds(amount, view).Right < Bounds(refresh, view).Left,
                    $"{locale}/{width}: right edges of button ({edge}), input ({Bounds(input, view).Right}) and refresh ({Bounds(refresh, view).Right}) align");
            }
        }
        clock.Advance(TimeSpan.FromSeconds(4));
        foreach (var (width, geometry) in checkedLayout)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: hiding success must not move the layout");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Success disappears after four seconds");
        AssertEqual(Visibility.Visible, permissions.Visibility, "The permission row outlives success feedback");
        AssertEqual(true, DisplayText(amount).EndsWith("$0", StringComparison.Ordinal), "Keep a real zero balance after hiding feedback");
        vm.UserCredit = "0.00";
        SettingsLayoutSuite.Layout(view, 320);
        AssertEqual(true, DisplayText(amount).EndsWith("$0.00", StringComparison.Ordinal), "Preserve the precision of zero balances");
        AssertEqual(Visibility.Visible, amount.Visibility, "Zero is a known balance");
        AssertEqual(Visibility.Hidden, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "Zero replaces the placeholder");

        http.GetResponseJson = "{}";
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        AssertEqual(false, vm.HasPermissionDetails, "A failed check cannot show stale grants");
        Measure(320);
        AssertEqual(Visibility.Visible, permissions.Visibility, "Keep the row even if validation is inconclusive");
        AssertEqual(unknown, AutomationProperties.GetItemStatus(speechMark), "Do not infer a speech denial from an invalid response");
        AssertEqual(unknown, AutomationProperties.GetItemStatus(walletMark), "Do not infer a wallet denial from an invalid response");
        AssertEqual(unknown, speechState.Text, "An inconclusive check shows the unknown speech status");
        AssertEqual(unknown, walletState.Text, "An inconclusive check shows the unknown balance status");
        foreach (var (width, geometry) in checkedLayout)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: failure must not move the layout");
            AssertEqual(Visibility.Visible, unverified.Visibility, "A malformed response cannot prove rejection");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Unverified"), StatusText(unverified).Text,
                "Explain an inconclusive result");
            CheckPlacement(card, validate, unverified, locale, width);
        }
        http.GetException = new System.Net.Http.HttpRequestException("rejected", null, System.Net.HttpStatusCode.Unauthorized);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        foreach (var (width, geometry) in checkedLayout)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: rejection must not move the layout");
            AssertEqual(Visibility.Visible, failure.Visibility, "A rejected key shows the error");
            AssertEqual(Visibility.Hidden, unverified.Visibility, "The previous warning is hidden");
            AssertEqual(Visibility.Hidden, feedback.Visibility, "Never overlap the two messages");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Error"), StatusText(failure).Text,
                "Use the localized error text");
            CheckPlacement(card, validate, failure, locale, width);
        }
        http.GetException = null;
        http.GetResponseJson = BillingWithoutTts;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        AssertEqual(Visibility.Visible, failure.Visibility, "Missing speech access rejects the key");
        AssertEqual(missing, speechState.Text, "Show the denied speech state beside the required label");
        AssertEqual(required, speechRole.Text, "Denied speech is still required");
        AssertEqual(granted, walletState.Text, "Report wallet access independently of speech");
        AssertEqual(Visibility.Collapsed, ((FrameworkElement)account.Description).Visibility,
            "Missing speech permission does not add a message to the account card");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_TtsRequired"),
            ((TextBlock)card.Description).Text, "Only validation describes the missing speech permission");

        http.GetResponseJson = TtsOnly;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        var line = (Grid)view.FindName("BalanceLine");
        var help = (Border)view.FindName("BillingHelp");
        AssertEqual(Visibility.Collapsed, line.Visibility, "No stale balance or refresh icon for an unprivileged key");
        AssertEqual(true, ((FrameworkElement)account.Description).IsVisible, "Only a confirmed billing restriction shows the help");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_Restricted"),
            ((TextBlock)view.FindName("BalanceDescription")).Text, "Explain the missing wallet permission");
        var toggle = (ToggleButton)view.FindName("BillingHelpToggle");
        var popup = (Popup)view.FindName("BillingPopup");
        AssertEqual(true, toggle.Visibility == Visibility.Visible && !popup.IsOpen, "Only the information icon appears before activation");
        var edit = (TextBlock)view.FindName("BillingEditStep");
        var page = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_KeysPage");
        var instruction = string.Format((string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_EditKey"), page);
        var hintClock = new ManualStreamingTimeProvider();
        view.BillingPopover.Clock = hintClock;
        var heading = (TextBlock)view.FindName("BillingHelpTitle");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_How"), heading.Text,
            "The localized authorization title heads the instructions");
        foreach (var width in baseline.Keys)
        {
            Measure(width);
            Idle();
            var next = Bounds(key, view);
            toggle.IsChecked = true;
            Idle();
            AssertEqual(true, popup.IsOpen && help.IsVisible && ReferenceEquals(toggle, popup.PlacementTarget),
                $"{locale}/{width}: the instructions open beside the missing grant");
            AssertEqual(next, Bounds(key, view), "The popover never moves the API Key card");
            AssertEqual(instruction, DisplayText(edit), "The localized sentence retains its word order and spaces");
            var steps = AvatarPreviewSuite.Visuals(help).OfType<TextBlock>().ToArray();
            foreach (var stepKey in new[] { "Credit_EditKey", "Credit_Customize", "Credit_Enable" })
            {
                var step = stepKey == "Credit_EditKey" ? edit
                    : steps.Single(t => t.Text == (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_" + stepKey));
                var bounds = Bounds(step, help);
                AssertEqual(true, bounds.Top >= Bounds(heading, help).Bottom && bounds.Width > 0
                    && bounds.Right <= help.ActualWidth + 1 && bounds.Bottom <= help.ActualHeight + 1,
                    $"{locale}/{width}: {stepKey} follows the heading and fits the popover");
            }
            toggle.IsChecked = false;
            Idle();
            AssertEqual(false, popup.IsOpen, "Reactivating the icon dismisses the instructions");
        }
        toggle.IsChecked = true;
        Idle();
        var wasOver = popup.Child.IsMouseOver;
        try
        {
            AvatarPreviewSuite.SetHover(popup.Child, true);
            popup.Child.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
            hintClock.Advance(TimeSpan.FromSeconds(7));
            Idle();
            AssertEqual(true, popup.IsOpen, "The hyperlink stays available while the pointer is in the popover");
            AvatarPreviewSuite.SetHover(popup.Child, false);
            popup.Child.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
            hintClock.Advance(TimeSpan.FromSeconds(6));
            Idle();
            AssertEqual(false, popup.IsOpen, "Idle authorization help dismisses six seconds after leaving");
        }
        finally { AvatarPreviewSuite.SetHover(popup.Child, wasOver); }
        toggle.IsChecked = true;
        Idle();
        AssertEqual(false, vm.RefreshCreditCommand.CanExecute(null), "Do not query a known missing grant");
        AssertEqual(Visibility.Visible, permissions.Visibility, "Wallet instructions and permission results coexist");
        AssertEqual(granted, AutomationProperties.GetItemStatus(speechMark), "Speech remains available without billing");
        AssertEqual(missing, AutomationProperties.GetItemStatus(walletMark), "Only billing is denied");
        var expectedHint = $"{view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_Balance")} · {optional} · {missing}";
        AssertEqual(expectedHint, AutomationProperties.GetName(wallet), "Assistive tools retain the grant state and requirement");
        AssertEqual(expectedHint, wallet.ToolTip, "The tooltip agrees with the visible balance badge");
        AssertEqual(granted, speechState.Text, "The speech grant remains visible beside its requirement");
        AssertEqual(missing, walletState.Text, "The balance denial remains visible beside its requirement");
        AssertEqual(optional, walletRole.Text, "A denied balance query remains optional");
        var labels = AvatarPreviewSuite.Visuals(permissions).OfType<TextBlock>().Select(t => t.Text);
        AssertEqual(false, labels.Any(t => t.Contains("models:read", StringComparison.Ordinal) || t.Contains("Voice Models", StringComparison.Ordinal)),
            "Anonymous model lookup is not a permission row");

        http.GetResponseJson = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        AssertEqual(true, !popup.IsOpen && toggle.Visibility == Visibility.Collapsed, "Rechecking after the grant retires the instructions");
        AssertEqual(Visibility.Visible, line.Visibility, "The balance control returns as soon as access is granted");
        http.GetResponseJson = TtsOnly;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        AssertEqual(true, toggle.Visibility == Visibility.Visible && !popup.IsOpen, "Revocation restores the icon without opening help");
        toggle.IsChecked = true;
        Idle();
        AssertEqual(true, popup.IsOpen, "The authorization steps are open for the current key");
        vm.ApiKey = "";
        Idle();
        AssertEqual(false, popup.IsOpen, "Editing the key retires the open authorization instructions");
        AssertEqual(false, vm.HasPermissionSummary || vm.HasPermissionDetails, "Key edits retire the report");
        AssertEqual(Visibility.Collapsed, permissions.Visibility, "A cleared key has no permission footer");
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: clearing the error must not move the layout");
        AssertEqual(Visibility.Collapsed, toggle.Visibility, "A different key cannot inherit authorization steps");
        AssertEqual(Visibility.Hidden, failure.Visibility, "Editing the key clears the error");
        AssertEqual(Visibility.Visible, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "A different key needs a fresh balance");

        vm.ApiKey = AppliedKey;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        toggle.IsChecked = true;
        Idle();
        AssertEqual(true, popup.IsOpen, "The help also opens after a fresh validation");
        source.RootVisual = null;
        Idle();
        AssertEqual(false, popup.IsOpen, "Unloading the card retires its popover");
    }
}
