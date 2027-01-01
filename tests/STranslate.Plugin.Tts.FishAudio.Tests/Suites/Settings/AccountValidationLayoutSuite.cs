using System.Windows;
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
        var arrow = (Grid)view.FindName("CreditRefreshIcon");
        SettingsLayoutSuite.Layout(view);
        var label = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_AccountInfo"), card.Header, "Localize the account title");
        AssertEqual(Visibility.Visible, placeholder.Visibility, "An unchecked balance has a placeholder");
        AssertEqual(null, card.Description, "An unchecked balance needs no permission instructions");
        var notLoaded = view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_NotLoaded");
        AssertEqual($"{label}\u2002{notLoaded}", DisplayText(placeholder),
            "Show the localized placeholder without a currency symbol");
        AssertEqual(Visibility.Collapsed, amount.Visibility, "Do not imply zero before a balance arrives");

        foreach (var width in new[] { 600d, 320d, 475d, 476d })
        {
            vm.UserCredit = "24.46082500";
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
            AssertEqual(BaselineAlignment.Center, caption.BaselineAlignment, "Center the smaller label beside the digits");
            AssertEqual(BaselineAlignment.Center, currency.BaselineAlignment, "Center the currency sign beside the digits");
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
            var center = new Point(refreshBounds.Left + refreshBounds.Width / 2, refreshBounds.Top + refreshBounds.Height / 2);
            var pivot = arrow.TranslatePoint(new Point(arrow.ActualWidth / 2, arrow.ActualHeight / 2), card);
            AssertEqual(true, Math.Abs(arrow.ActualWidth - 14) <= 1 && Math.Abs(arrow.ActualHeight - 14) <= 1,
                $"The arrow matches the scale of the balance digits at {width} DIP");
            AssertEqual(true, Math.Abs(refreshBounds.Width - 28) <= 1 && Math.Abs(refreshBounds.Height - 28) <= 1
                && Math.Abs(pivot.X - center.X) <= 1 && Math.Abs(pivot.Y - center.Y) <= 1,
                $"The arrow rotates about the center of its unchanged click target at {width} DIP");
            if (width >= 476)
                AssertEqual(true, value.X > title.X + header.ActualWidth && value.Y < title.Y + header.ActualHeight,
                    $"Balance shares the title row on the right at {width} DIP");
            else
                AssertEqual(true, value.Y >= title.Y + header.ActualHeight && Math.Abs(value.X - title.X) <= 1,
                    $"Balance sits below the title at {width} DIP");

            foreach (var credit in new[] { "0", "" })
            {
                vm.UserCredit = credit;
                SettingsLayoutSuite.Layout(view, width);
                var updated = Bounds(refresh, card);
                AssertEqual(true, Math.Abs(updated.Top - refreshBounds.Top) <= 1 && Math.Abs(updated.Right - refreshBounds.Right) <= 1,
                    $"Unknown, zero and full balances keep the refresh target in place at {width} DIP");
            }
        }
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
        using var source = new HwndSource(new HwndSourceParameters("Permission instructions")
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
        var refreshIcon = (Grid)view.FindName("CreditRefreshIcon");
        var progress = (Grid)view.FindName("CreditProgress");
        var searchProgress = (Grid)view.FindName("SearchProgress");
        AssertEqual(true, ReferenceEquals(progress.Style, searchProgress.Style)
            && ReferenceEquals(((FrameworkElement)progress.Children[0]).Style, ((FrameworkElement)searchProgress.Children[0]).Style),
            "Manual refresh and search should render the same progress ring and animation");
        RotateTransform RefreshTransform() => (RotateTransform)progress.RenderTransform;
        var feedback = (Border)view.FindName("ValidationSuccess");
        var checking = (Border)view.FindName("ValidationChecking");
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
        var toggle = (ToggleButton)view.FindName("PermissionHelpToggle");
        var popup = (Popup)view.FindName("PermissionPopup");
        var speechStep = (TextBlock)view.FindName("SpeechGrantStep");
        var walletStep = (TextBlock)view.FindName("WalletGrantStep");
        var models = (Border)view.FindName("VoicePermission");
        var voiceStep = (TextBlock)view.FindName("VoiceGrantStep");
        var voiceHint = (TextBlock)view.FindName("VoiceGrantHint");

        void CheckUnavailableBalance()
        {
            var unavailable = (TextBlock)view.FindName("BalanceUnavailable");
            var placeholder = (TextBlock)view.FindName("CreditPlaceholder");
            AssertEqual(true, unavailable.IsVisible && !amount.IsVisible && !placeholder.IsVisible,
                "Restricted billing replaces both the amount and the unchecked state");
            var reference = placeholder.Inlines.OfType<Run>().ToArray();
            var actual = unavailable.Inlines.OfType<Run>().ToArray();
            AssertEqual(3, actual.Length, "Show one balance label, separator and status");
            AssertEqual(reference[0].Text, actual[0].Text, "Use the same localized balance label");
            AssertEqual("\u2002", actual[1].Text, "Keep the same spacing before the balance status");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_Unavailable"), actual[2].Text,
                "A missing grant is distinct from an unchecked balance");
            AssertEqual(12d, actual[0].FontSize, "Match the balance label on the amount row");
            AssertEqual(14d, actual[2].FontSize, "Use the same status size whether checked or restricted");
            for (var i = 0; i < actual.Length; i++)
            {
                AssertEqual(reference[i].FontFamily, actual[i].FontFamily, "Balance text uses one typeface");
                AssertEqual(reference[i].FontSize, actual[i].FontSize, "Balance text keeps its size");
                AssertEqual(reference[i].FontWeight, actual[i].FontWeight, "Balance text keeps its weight");
                AssertEqual(reference[i].BaselineAlignment, actual[i].BaselineAlignment, "Align the label with either message");
                AssertEqual(reference[i].Foreground.ToString(), actual[i].Foreground.ToString(), "Use the same theme colors");
            }
        }

        void CheckReport(bool? speechAccess, bool? balanceAccess, bool showVoice = false)
        {
            var showSpeech = speechAccess == false;
            var showBalance = balanceAccess == false;
            if (showBalance) CheckUnavailableBalance();
            AssertEqual(showSpeech, speech.IsVisible, "Only show speech when denied");
            AssertEqual(showBalance, wallet.IsVisible, "Only show balance when denied");
            AssertEqual(showVoice, models.IsVisible, "Voice access appears only if explicitly missing");
            AssertEqual(showSpeech || showBalance || showVoice, toggle.IsVisible, "All missing permissions share one help button");
            AssertEqual(showSpeech || showBalance || showVoice ? Visibility.Visible : Visibility.Collapsed, permissions.Visibility,
                "No permission row remains when nothing is missing");
            if (!permissions.IsVisible) return;
            var footer = Bounds(permissions, view);
            var firstPill = Bounds(showSpeech ? speech : showBalance ? wallet : models, view);
            var description = Bounds((FrameworkElement)key.Description, view);
            AssertEqual(new Thickness(0), permissions.BorderThickness, "Permission feedback does not add a divider");
            AssertEqual(true, Math.Abs(firstPill.Left - description.Left) <= 1,
                $"{locale}/{view.Width}: first permission starts at {firstPill.Left}, API Key link at {description.Left}");
            AssertEqual(true, ReferenceEquals(key.Parent, permissions.Parent) && !ReferenceEquals(card.Parent, permissions.Parent)
                && footer.Top >= Bounds(key, view).Bottom - 1 && footer.Bottom <= Bounds(card, view).Top + 1,
                $"{locale}: missing permissions sit below the key input and before validation");
            AssertEqual(1, AvatarPreviewSuite.Visuals(permissions).OfType<ToggleButton>().Count(), "One information icon");
            var help = Bounds(toggle, view);
            AssertEqual(true, Math.Abs(help.Right - footer.Right) <= 1
                && Math.Abs(help.Top + help.Height / 2 - firstPill.Top - firstPill.Height / 2) <= 1,
                $"{locale}/{view.Width}: help stays at the right end of the first visible permission");
            AssertEqual(true, Math.Abs(firstPill.Top - footer.Top) <= 1,
                $"{locale}/{view.Width}: no blank row above the first missing permission");
            if (showSpeech && showBalance)
            {
                var second = Bounds(wallet, view);
                AssertEqual(true, firstPill.Bottom < second.Top && Math.Abs(firstPill.Left - second.Left) <= 1
                    && second.Bottom <= footer.Bottom,
                    $"{locale}/{view.Width}: balance has its own row aligned below speech");
            }
            if (showVoice && (showSpeech || showBalance))
            {
                var last = Bounds(models, view);
                var preceding = Bounds(showBalance ? wallet : speech, view);
                AssertEqual(true, last.Top > preceding.Bottom && Math.Abs(firstPill.Left - last.Left) <= 1
                    && last.Bottom <= footer.Bottom, "Voice access comes last, on a separate aligned row");
            }
            foreach (var (id, row, visible) in new[]
            {
                ("Speech", speech, showSpeech), ("Balance", wallet, showBalance), ("Voice", models, showVoice),
            })
            {
                AssertEqual(visible ? Visibility.Visible : Visibility.Collapsed, row.Visibility, "A granted row occupies no space");
                if (!visible) continue;
                var captions = AvatarPreviewSuite.Visuals(row).OfType<TextBlock>().Where(text => text.IsVisible).ToArray();
                foreach (var (suffix, resource) in new[] { ("Label", id), ("Status", "Missing") })
                {
                    var label = (TextBlock)view.FindName(id + suffix);
                    AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_" + resource),
                        label.Text, $"{locale}/{view.Width}: {label.Name} has the expected caption");
                    var bounds = Bounds(label, view);
                    AssertEqual(true, label.IsVisible && bounds.Width > 0 && bounds.Left >= footer.Left - 1
                        && bounds.Right <= Bounds(toggle, view).Left + 1 && bounds.Right <= Bounds(row, view).Right + 1,
                        $"{locale}/{view.Width}: {label.Name} fits in the permissions area");
                }
                AssertEqual(2, captions.Length, "Only the permission and its status appear beside help");
                if (locale == "zh-cn" && view.Width >= 320)
                    AssertEqual(true, Math.Abs(Bounds(captions[0], view).Top - Bounds(captions[1], view).Top) <= 2,
                        $"{view.Width}: the Chinese status stays beside its permission");
                AssertEqual(true, Bounds(row, view).Right <= Bounds(toggle, view).Left, "The pill cannot cover the help icon");
            }
        }

        void CheckSteps(bool needsSpeech, bool needsWallet, bool needsVoice = false)
        {
            AssertEqual(true, popup.IsOpen, "Open the common authorization instructions");
            var popupBrush = (SolidColorBrush)view.FindResource("SolidBackgroundFillColorBaseBrush");
            AssertEqual(new CornerRadius(10), view.PermissionHelp.CornerRadius, "Permission help matches the guide corners");
            AssertEqual(new Rect(0, 0, 16, 8), view.PermissionPointer.Data.Bounds, "Permission help matches the guide pointer");
            AssertEqual(popupBrush, view.PermissionHelp.Background, "Authorization instructions use the menu base");
            AssertEqual(popupBrush, view.PermissionPointer.Fill, "The authorization pointer matches its surface");
            AssertEqual(true, view.PermissionHelp.BorderBrush is SolidColorBrush { Color.A: > 0 } outline
                && view.PermissionPointer.Stroke is SolidColorBrush tip && tip.Color == outline.Color
                && view.MenuPointer.Stroke is SolidColorBrush menu && menu.Color == outline.Color,
                "Authorization instructions share the menu outline and pointer brush");
            AssertEqual(needsSpeech, speechStep.IsVisible, "Only mention Text to Speech when needed");
            AssertEqual(needsWallet, walletStep.IsVisible, "Only mention Billing / Wallet Read when needed");
            AssertEqual(needsVoice, voiceStep.IsVisible, "Only show the Voice Models path if needed");
            AssertEqual(needsVoice, voiceHint.IsVisible, "Only show anonymous limits when model access is missing");
            if (needsVoice)
            {
                AssertEqual("Voice Models → Read", voiceStep.Text, "Use the console label");
                AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Permission_VoiceHint"), voiceHint.Text,
                    "The note follows the interface language");
                var hint = Bounds(voiceHint, view.PermissionHelp);
                AssertEqual(true, hint.Width > 0 && hint.Bottom <= view.PermissionHelp.ActualHeight
                    && hint.Right <= view.PermissionHelp.ActualWidth + 1, "The anonymous access note fits inside the surface");
            }
            foreach (var step in new[] { speechStep, walletStep, voiceStep }.Where(element => element.IsVisible))
            {
                var rendered = Bounds(step, (FrameworkElement)popup.Child);
                AssertEqual(true, step.FontSize == 12 && Math.Abs(rendered.Height - step.ActualHeight) < .01,
                    $"{locale}/{view.Width}: {step.Name} keeps the original 12 DIP type without scaling");
            }
            if (needsWallet)
            {
                AssertEqual("Billing & Compliance → Billing / Wallet Read", walletStep.Text, "Show the complete billing path");
                var surface = (Border)view.FindName("PermissionHelp");
                var path = Bounds(walletStep, surface);
                AssertEqual(true, walletStep.ActualWidth + 1 >= walletStep.DesiredSize.Width
                    && walletStep.ActualHeight < walletStep.FontSize * 1.8 && path.Height > 0
                    && path.Left >= surface.Padding.Left - 1 && path.Right <= surface.ActualWidth - surface.Padding.Right + 1
                    && path.Bottom <= surface.ActualHeight - surface.Padding.Bottom + 1,
                    $"{locale}/{view.Width}: the whole billing path fits on a single line within the popover padding");
                if (needsSpeech)
                {
                    var letter = Bounds((TextBlock)view.FindName("WalletGrantPrefix"), surface);
                    AssertEqual(true, letter.Left >= surface.Padding.Left - 1 && letter.Right <= path.Left + 1
                        && Math.Abs(letter.Top - path.Top) <= 1, "The b. prefix and billing path share one line");
                }
            }
            var index = 0;
            var count = (needsSpeech ? 1 : 0) + (needsWallet ? 1 : 0) + (needsVoice ? 1 : 0);
            foreach (var (name, needed) in new[]
            {
                ("SpeechGrantPrefix", needsSpeech), ("WalletGrantPrefix", needsWallet), ("VoiceGrantPrefix", needsVoice),
            })
            {
                var letter = (TextBlock)view.FindName(name);
                AssertEqual(needed && count > 1, letter.IsVisible, "Only multiple paths have prefixes");
                if (letter.IsVisible) AssertEqual("abc"[index++] + ".", letter.Text, "No skipped letters");
            }
            AssertEqual(true, ReferenceEquals(toggle, popup.PlacementTarget), "All instructions point to the same button");
            if (needsSpeech && needsWallet)
                AssertEqual(true, Bounds(speechStep, (FrameworkElement)popup.Child).Bottom <= Bounds(walletStep, (FrameworkElement)popup.Child).Top,
                    "Each authorization path has its own line");
        }

        var baseline = new[] { 600d, 320d, 475d, 476d }.ToDictionary(width => width, Measure);
        AssertEqual(null, view.FindName("PermissionsToggle"), "No extra action is needed to view permission results");
        AssertEqual(Visibility.Collapsed, permissions.Visibility, "No summary before manual validation");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Validation feedback starts hidden");
        AssertEqual(Visibility.Hidden, failure.Visibility, "No error before validation");
        AssertEqual(true, ReferenceEquals(vm.ValidateApiKeyCommand, validate.Command), "The button verifies only the key");
        AssertEqual(Visibility.Hidden, checking.Visibility, "No manual progress on an idle card");
        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => response.Task;
        var pending = vm.ValidateApiKeyCommand.ExecuteAsync(null);
        try
        {
            foreach (var (width, geometry) in baseline)
            {
                AssertEqual(geometry, Measure(width), $"{locale}/{width}: checking must not move the button or voice section");
                AssertEqual(true, checking.IsVisible && !validate.IsEnabled && !feedback.IsVisible && !failure.IsVisible && !unverified.IsVisible,
                    "Only the pending message is visible during a manual request");
                AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Checking"), StatusText(checking).Text,
                    "Show localized progress without a duration");
                AssertEqual(false, RefreshTransform().HasAnimatedProperties, "Key verification leaves the balance arrow still");
                CheckPlacement(card, validate, checking, locale, width);
            }
        }
        finally
        {
            http.GetAsyncHandler = null;
            response.SetResult(ScopedWithBilling);
            await pending.WaitAsync(RegressionExecution.Timeout);
        }
        AssertEqual(SelfUrl, http.GetUrls.Single(), "Validation never queries balance");
        AssertEqual("", vm.UserCredit, "Verification leaves the wallet untouched");
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: a full grant adds no extra row or divider");
        http.GetResponseJson = """{"credit":"0"}""";
        var walletResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) => walletResponse.Task;
        var idleSize = refresh.RenderSize;
        var refreshing = vm.RefreshCreditCommand.ExecuteAsync(null);
        try
        {
            Idle();
            AssertEqual(true, progress.IsVisible && !refreshIcon.IsVisible && !refresh.IsEnabled && RefreshTransform().HasAnimatedProperties,
                "The animated ring replaces the arrow during the manual refresh");
            AssertEqual(idleSize, refresh.RenderSize, "The ring preserves the balance button target");
            AssertEqual(new Point(.5, .5), progress.RenderTransformOrigin, "Rotate around the ring center");
        }
        finally
        {
            http.GetAsyncHandler = null;
            walletResponse.SetResult(http.GetResponseJson);
            await refreshing.WaitAsync(RegressionExecution.Timeout);
        }
        Idle();
        AssertEqual(true, refreshIcon.IsVisible && !progress.IsVisible && !RefreshTransform().HasAnimatedProperties
            && RefreshTransform().Angle == 0 && refresh.RenderSize == idleSize,
            "Completion restores the arrow and stops the hidden ring");
        AssertEqual(WalletUrl, http.LastGetUrl, "The icon requests the balance");
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: a short wallet result must not move the layout");
            CheckReport(true, true);
            AssertEqual(true, DisplayText(amount).EndsWith("$0", StringComparison.Ordinal), "Show the balance for the checked key");
            AssertEqual(true, ((FrameworkElement)card.HeaderIcon).ActualWidth > 0, "Show the check circle");
            AssertEqual(Visibility.Hidden, checking.Visibility, "Success replaces progress");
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
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: hiding success must not move the layout");
        AssertEqual(Visibility.Hidden, feedback.Visibility, "Success disappears after four seconds");
        CheckReport(true, true);
        AssertEqual(true, DisplayText(amount).EndsWith("$0", StringComparison.Ordinal), "Keep a real zero balance after hiding feedback");
        vm.UserCredit = "0.00";
        SettingsLayoutSuite.Layout(view, 320);
        AssertEqual(true, DisplayText(amount).EndsWith("$0.00", StringComparison.Ordinal), "Preserve the precision of zero balances");
        AssertEqual(Visibility.Visible, amount.Visibility, "Zero is a known balance");
        AssertEqual(Visibility.Hidden, ((TextBlock)view.FindName("CreditPlaceholder")).Visibility, "Zero replaces the placeholder");

        http.GetResponseJson = "{}";
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        CheckReport(null, null);
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: failure must not move the layout");
            AssertEqual(Visibility.Visible, unverified.Visibility, "A malformed response cannot prove rejection");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Unverified"), StatusText(unverified).Text,
                "Explain an inconclusive result");
            CheckPlacement(card, validate, unverified, locale, width);
        }
        http.GetException = new System.Net.Http.HttpRequestException("rejected", null, System.Net.HttpStatusCode.Unauthorized);
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        foreach (var (width, geometry) in baseline)
        {
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: rejection hides the old report");
            AssertEqual(false, permissions.IsVisible, "An invalid credential has no permission report");
            AssertEqual(Visibility.Hidden, checking.Visibility, "Rejection replaces progress");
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
        CheckReport(false, true);
        toggle.IsChecked = true;
        Idle();
        CheckSteps(true, false);
        toggle.IsChecked = false;
        Idle();
        AssertEqual(null, account.Description, "Missing speech access does not add an account description");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Validation_Description"),
            ((TextBlock)card.Description).Text, "The validation card does not repeat the missing permission notice");

        foreach (var (grants, speechAccess, balanceAccess, voiceAccess) in new[]
        {
            ("""{"key_type":"scoped","effective_scopes":["tts:write","billing:read"]}""", true, true, false),
            ("""{"key_type":"scoped","effective_scopes":["billing:read"]}""", false, true, false),
            ("""{"key_type":"scoped","effective_scopes":["models:read"]}""", false, false, true),
            (ScopedWithoutBilling, true, false, true),
        })
        {
            http.GetResponseJson = grants;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            Measure(320);
            CheckReport(speechAccess, balanceAccess, !voiceAccess);
            toggle.IsChecked = true;
            Idle();
            CheckSteps(!speechAccess, !balanceAccess, !voiceAccess);
            toggle.IsChecked = false;
            Idle();
            AssertEqual(speechAccess, vm.IsApiKeyVerified, "Only synthesis is required");
        }

        http.GetResponseJson = """{"key_type":"scoped","effective_scopes":[]}""";
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        foreach (var width in baseline.Keys)
        {
            Measure(width);
            CheckReport(false, false, true);
        }
        AssertEqual(true, vm.IsValidationRejected, "Missing all permissions fails the speech requirement");
        var help = (Border)view.FindName("PermissionHelp");
        foreach (var width in new[] { 320d, 600d, 320d })
        {
            Measure(width);
            toggle.IsChecked = true;
            Idle();
            CheckSteps(true, true, true);
            AssertEqual(width == 320 ? 6d : 12d, help.Padding.Left, "Reopening restores the appropriate gutter");
            toggle.IsChecked = false;
            Idle();
        }
        http.GetResponseJson = TtsOnly;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        CheckReport(true, false, true);
        AssertEqual(true, vm.IsApiKeyVerified && !vm.IsValidationRejected, "A billing grant is optional");
        var line = (Grid)view.FindName("BalanceLine");
        AssertEqual(Visibility.Collapsed, line.Visibility, "No stale balance or refresh icon for an unprivileged key");
        AssertEqual(true, ((TextBlock)view.FindName("BalanceUnavailable")).IsVisible, "Unavailable is distinct from unchecked");
        AssertEqual(false, popup.IsOpen, "Help stays closed until requested");
        var edit = (TextBlock)view.FindName("PermissionEditStep");
        var page = (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_KeysPage");
        var instruction = string.Format((string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Credit_EditKey"), page);
        var hintClock = new ManualStreamingTimeProvider();
        view.PermissionPopover.Clock = hintClock;
        var heading = (TextBlock)view.FindName("PermissionHelpTitle");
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
            CheckSteps(false, true, true);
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
        CheckReport(true, false, true);
        var labels = AvatarPreviewSuite.Visuals(permissions).OfType<TextBlock>().Select(t => t.Text);
        AssertEqual(false, labels.Any(t => t.Contains("models:read", StringComparison.Ordinal) || t.Contains("Voice Models", StringComparison.Ordinal)),
            "Permission pills use localized names rather than scope identifiers");

        http.GetResponseJson = ScopedWithBilling;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        CheckReport(true, true);
        AssertEqual(true, !popup.IsOpen && !toggle.IsVisible, "Rechecking after the grant retires the instructions");
        AssertEqual(Visibility.Visible, line.Visibility, "The balance control returns as soon as access is granted");
        http.GetResponseJson = TtsOnly;
        await vm.ValidateApiKeyCommand.ExecuteAsync(null);
        Measure(320);
        AssertEqual(true, toggle.IsVisible && !popup.IsOpen, "Revocation restores the icon without opening help");
        toggle.IsChecked = true;
        Idle();
        AssertEqual(true, popup.IsOpen, "The authorization steps are open for the current key");
        vm.ApiKey = "";
        Idle();
        AssertEqual(false, popup.IsOpen, "Editing the key retires the open authorization instructions");
        AssertEqual(false, vm.HasMissingPermissions, "Key edits retire the report");
        AssertEqual(Visibility.Collapsed, permissions.Visibility, "A cleared key has no permission footer");
        foreach (var (width, geometry) in baseline)
            AssertEqual(geometry, Measure(width), $"{locale}/{width}: clearing the error must not move the layout");
        AssertEqual(false, toggle.IsVisible, "A different key cannot inherit authorization steps");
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
