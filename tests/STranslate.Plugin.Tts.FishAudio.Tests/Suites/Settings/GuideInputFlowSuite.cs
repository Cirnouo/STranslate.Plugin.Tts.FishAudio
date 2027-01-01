using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static StaTestHost;
using static TestAssertions;

internal static class GuideInputFlowSuite
{
    internal static Task EscapeAndRebindAsync() => RunOnStaThreadAsync(() =>
    {
        var first = new Settings { Guide = GuideStorageSuite.ResumeAt(GuideItem.Generation) };
        var second = new Settings { Guide = GuideStorageSuite.ResumeAt(GuideItem.Audio) };
        var firstContext = CreateContext(settings: first);
        var secondContext = CreateContext(settings: second);
        using var old = new SettingsViewModel(firstContext, first, null, null, enableGuide: true);
        using var current = new SettingsViewModel(secondContext, second, null, null, enableGuide: true);
        var view = SettingsLayoutSuite.CreateThemedView(old);
        var host = new ScrollViewer { Height = 420, Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        using var source = Attach(host);
        var guide = (GuideBubble)view.FindName("Guide");
        var skip = (Button)guide.FindName("SkipGuide");
        var stay = (Button)guide.FindName("ContinueGuide");
        var confirmation = (Button)guide.FindName("ConfirmSkip");
        var generation = (FrameworkElement)view.FindName("GenerationSection");
        var audio = (FrameworkElement)view.FindName("AudioSection");
        var outline = (FrameworkElement)view.FindName("GuideOutline");
        AssertEqual(true, old.IsGenerationStep && generation.IsEnabled && !audio.IsEnabled, "The old service resumes its final tip");
        CheckPointer(guide, atBottom: true);
        skip.Focus();
        Invoke(skip);
        AssertEqual(true, old.IsConfirmingSkip && stay.IsKeyboardFocused && !generation.IsEnabled && !outline.IsVisible,
            "Confirmation starts on Continue and blocks the previous section");
        AssertEqual(false, guide.Pointer.IsVisible, "Skip confirmation has a closed outline without a pointer");
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(stay)!, Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        stay.RaiseEvent(escape);
        Drain();
        AssertEqual(true, escape.Handled && !old.IsConfirmingSkip && skip.IsKeyboardFocused,
            "Escape cancels only the confirmation and restores its trigger");
        AssertEqual(true, generation.IsEnabled && !audio.IsEnabled && outline.IsVisible,
            "Cancelling restores the same spotlight and section");
        Invoke(skip);
        AssertEqual(true, confirmation.IsVisible, "A new skip request displays confirmation again");

        view.DataContext = current;
        SettingsLayoutSuite.Layout(host, Width);
        AssertEqual(false, old.IsConfirmingSkip || current.IsConfirmingSkip || confirmation.IsVisible,
            "A pending skip cannot cross a service change");
        AssertEqual(true, current.IsAudioStep && audio.IsEnabled && !generation.IsEnabled,
            "The replacement service controls which section accepts input");
        CheckPointer(guide, atBottom: false);
        old.RequestSkipCommand.Execute(null);
        Drain();
        AssertEqual(true, old.IsConfirmingSkip && !confirmation.IsVisible && audio.IsEnabled,
            "Notifications from the detached service no longer move the overlay");
        Invoke(skip);
        Invoke(confirmation);
        AssertEqual(true, current.IsFullEditor && !guide.IsVisible && audio.IsEnabled && generation.IsEnabled,
            "Explicit confirmation unlocks the replacement editor");
        AssertEqual(0, ((ContextProxy)(object)firstContext).SaveCount, "Cancelling and detaching preserve the first service's progress");
        AssertEqual(1, ((ContextProxy)(object)secondContext).SaveCount, "Only the confirmed skip is saved");
        AssertEnumerableEqual(new[] { GuideItem.Generation }, first.Guide.Pending, "The old service still needs its final tip");
        AssertEqual(false, second.Guide.Pending.Any(), "The new service completes its own round");
    });

    internal static Task VoiceFocusRevealAsync() => RunOnStaThreadAsync(() =>
    {
        var settings = new Settings { Guide = GuideStorageSuite.ResumeAt(GuideItem.DefaultVoice) };
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings, null, null, enableGuide: true)
        {
            HasSearched = true,
            SearchResultCount = 6,
            SearchResults = Enumerable.Range(1, 6).Select(index => new VoiceSearchItem
            {
                Id = FavoriteVoicesSuite.Id(index), Title = "Voice " + index,
                Description = "Offline sample", Languages = ["en", "ja"],
            }).ToList(),
        };
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var host = new ScrollViewer { Height = 480, Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        using var source = Attach(host);
        var guide = (GuideBubble)view.FindName("Guide");
        var first = (Button)view.FindName("SearchSubmitButton");
        var last = Descendants(view).OfType<Button>().Single(button => button.IsVisible
            && ReferenceEquals(button.Command, vm.SelectVoiceCommand) && ReferenceEquals(button.CommandParameter, vm.SearchResults[^1]));
        var popupBrush = (SolidColorBrush)view.FindResource("SolidBackgroundFillColorBaseBrush");
        AssertEqual(popupBrush, guide.Surface.Background, "The guide uses the menu base");
        AssertEqual(popupBrush, guide.Pointer.Fill, "The guide pointer matches its surface");
        var backing = ((Grid)guide.Surface.Parent).Children.OfType<Border>().Single(border => border != guide.Surface);
        AssertEqual(popupBrush, backing.Background, "The guide outline is backed by the theme base");
        AssertEqual(guide.Surface.RenderSize, backing.RenderSize, "The backing reaches all four edges");
        AssertEqual(new Thickness(0), backing.BorderThickness, "The dimmed editor cannot show through the translucent stroke");
        AssertEqual(true, guide.Surface.BorderBrush is SolidColorBrush { Color.A: > 0 } outline
            && view.MenuPointer.Stroke is SolidColorBrush menu && menu.Color == outline.Color
            && guide.Pointer.Stroke is SolidColorBrush tip && tip.Color == outline.Color,
            "Guide surface, pointer and language overflow share the visible theme stroke");
        AssertEqual((Thickness)view.FindResource("FlyoutBorderThemeThickness"), guide.Surface.BorderThickness, "Guide stroke thickness follows the theme");
        AssertEqual(new CornerRadius(10), guide.Surface.CornerRadius, "The guide keeps its original corner radius");
        AssertEqual(new Rect(0, 0, 16, 8), guide.Pointer.Data.Bounds, "The guide keeps its original 16 by 8 DIP pointer");
        AssertEqual(view.MenuPointer.Data.Bounds, guide.Pointer.Data.Bounds, "The guide uses the same pointer dimensions as language overflow");
        AssertEqual(view.MenuPointer.StrokeLineJoin, guide.Pointer.StrokeLineJoin, "The guide rounds the pointer apex like language overflow");
        AssertEqual(true, vm.IsDefaultVoiceStep && guide.IsVisible && host.ScrollableHeight > 0,
            "The voice step has a scrollable result list");
        var start = host.VerticalOffset;
        FocusAndCheck(last);
        AssertEqual(true, host.VerticalOffset > start, "Focusing the last card moves the real host viewport");
        var lower = host.VerticalOffset;
        FocusAndCheck(first);
        AssertEqual(true, host.VerticalOffset < lower, "Returning to Search reveals the field below the guide again");
        AssertEqual(0, http.GetCallCount, "Keyboard focus alone cannot submit a voice search");
        AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Keyboard traversal cannot apply a card or advance the guide");
        AssertEqual("", vm.VoiceId, "Focus leaves the default voice random");

        void FocusAndCheck(Button button)
        {
            button.Focus();
            SettingsLayoutSuite.Layout(host, Width);
            Drain();
            host.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), host);
            var guideBottom = guide.TranslatePoint(new Point(0, guide.ActualHeight), host).Y;
            AssertEqual(true, button.IsKeyboardFocused && center.Y > guideBottom && center.Y < host.ActualHeight,
                "The guided control has keyboard focus in the visible region below the bubble");
            var hit = host.InputHitTest(center) as Visual;
            AssertEqual(true, hit == button || hit is not null && button.IsAncestorOf(hit),
                "The spotlight passes input through to the revealed action");
        }
    });

    internal static Task EditableAndInlineCursorsAsync() => RunOnStaThreadAsync(() =>
    {
        var combo = new ComboBox { Width = 220, IsEditable = true, ItemsSource = new[] { "First", "Second" }, SelectedIndex = 0 };
        var text = new Run("Voice action");
        var linkText = new Run("Details");
        var link = new Hyperlink(linkText) { Cursor = Cursors.Cross };
        var line = new TextBlock();
        line.Inlines.Add(text);
        line.Inlines.Add(link);
        var action = new Border { Child = line, Padding = new Thickness(8) };
        ActionCursor.SetIsAction(action, true);
        var marker = new VoiceTagIcon { Width = 16, Height = 16, VoiceTag = "female", Cursor = Cursors.Arrow };
        var title = new Button { Content = marker };
        var root = new StackPanel();
        root.Children.Add(combo);
        root.Children.Add(action);
        root.Children.Add(title);
        SettingsLayoutSuite.ApplyTheme(root);
        foreach (var suffix in new[] { "", "Dark1", "Dark2", "Dark3", "Light1", "Light2", "Light3" })
            root.Resources["SystemAccentColor" + suffix] = Color.FromRgb(0x00, 0x78, 0xd4);
        using var source = Attach(root);
        var editor = Descendants(combo).OfType<TextBox>().First(control => control.IsVisible);
        editor.CaretBrush = Brushes.Black;
        editor.SelectionBrush = Brushes.DodgerBlue;
        var arrow = Descendants(combo).OfType<ToggleButton>().First(control => control.IsVisible);
        var chrome = (UIElement)VisualTreeHelper.GetChild(combo, 0);
        var before = (combo.SelectedIndex, combo.Text, combo.IsDropDownOpen);
        var native = (Query(combo), Query(chrome), Query(editor), Query(linkText), Query(marker));
        ActionCursor.SetIsScope(root, true);
        try
        {
            AssertEqual(native, (Query(combo), Query(chrome), Query(editor), Query(linkText), Query(marker)),
                "Editable chrome, editor, hyperlink and the informational tag keep their own cursors");
            AssertEqual(Cursors.Hand, Query(arrow), "Only the dropdown button offers an action within the editable field");
            AssertEqual(Cursors.Hand, Query(text), "An inline Run inherits its explicit action through its content parent");
            AssertEqual(Cursors.Hand, Query(title), "The copy button is actionable outside the tag");
            ActionCursor.SetIsAction(action, false);
            AssertEqual(false, Query(text) == Cursors.Hand, "Retiring the inline action immediately releases its text");
            ActionCursor.SetIsAction(action, true);
            action.IsEnabled = false;
            AssertEqual(false, Query(text) == Cursors.Hand, "A disabled ancestor keeps inline text passive");
            AssertEqual(before, (combo.SelectedIndex, combo.Text, combo.IsDropDownOpen),
                "Cursor queries neither edit nor open the combo");
        }
        finally { ActionCursor.SetIsScope(root, false); }
        action.IsEnabled = true;
        AssertEqual(false, Query(text) == Cursors.Hand, "An action flag has no effect once the owned cursor scope is detached");
    });

    internal static Task LanguageOverflowLifetimeAsync() => RunOnStaThreadAsync(() =>
    {
        var tags = new VoiceLanguageTags { Languages = SearchAdjustmentSuite.ExpectedLanguages, Width = 202 };
        var panel = new StackPanel();
        panel.Children.Add(new Border { Height = 36 });
        panel.Children.Add(tags);
        panel.Children.Add(new Border { Height = 740 });
        var scroll = new ScrollViewer { Height = 390, Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SettingsLayoutSuite.ApplyTheme(scroll);
        using var source = Attach(scroll);
        var more = (Button)tags.FindName("MoreButton");
        var popup = (Popup)tags.FindName("LanguagePopup");
        var peer = UIElementAutomationPeer.CreatePeerForElement(more)!;
        var expansion = (IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)!;
        try
        {
            tags.UiLocale = "invalid/locale";
            SettingsLayoutSuite.Layout(scroll, Width);
            var inline = (Panel)tags.FindName("InlinePanel");
            var labels = inline.Children.OfType<ContentControl>().Select(item => item.Content).OfType<VoiceLanguageLabel>();
            AssertEqual(VoiceLanguagePresentation.Describe("en", "en").Name, labels.First().Name,
                "An invalid host locale falls back to the English language names");
            AssertEqual(true, more.IsVisible && scroll.ScrollableHeight > 0, "The constrained row has a real overflow trigger");
            expansion.Expand();
            Drain();
            AssertEqual(true, tags.IsPopupOpen && popup.Child.IsVisible, "Automation opens the separate language popup");
            scroll.ScrollToVerticalOffset(12);
            Drain();
            AssertEqual(ExpandCollapseState.Collapsed, expansion.ExpandCollapseState, "Scrolling the ancestor dismisses overflow");
            AssertEqual(false, tags.IsPopupOpen, "No popup remains attached to the old anchor position");
            scroll.Height = 10;
            SettingsLayoutSuite.Layout(scroll, Width);
            tags.OpenPopup();
            AssertEqual(false, tags.IsPopupOpen, "A clipped viewport cannot host an interactive menu");
            scroll.Height = 390;
            SettingsLayoutSuite.Layout(scroll, Width);
            expansion.Expand();
            Drain();
            AssertEqual(ExpandCollapseState.Expanded, expansion.ExpandCollapseState, "After resizing, the same peer can reopen");
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(popup.Child)!, Environment.TickCount, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            InputManager.Current.ProcessInput(escape);
            Drain();
            AssertEqual(true, escape.Handled && !tags.IsPopupOpen && more.IsKeyboardFocused,
                "Escape from the new popup restores keyboard focus to the surviving trigger");
            expansion.Expand();
            Drain();
            tags.Languages = ["en"];
            SettingsLayoutSuite.Layout(scroll, Width);
            AssertEqual(true, !tags.IsPopupOpen && !more.IsVisible, "Replacing the languages retires the popup and overflow action together");
        }
        finally { tags.ClosePopup(); }
    });

    private const int Width = 460;

    private static void CheckPointer(GuideBubble guide, bool atBottom)
    {
        var pointer = guide.Pointer;
        var geometry = pointer.Data.Bounds;
        var tip = pointer.TranslatePoint(new Point(geometry.Width / 2, geometry.Top), guide.Surface);
        var root = pointer.TranslatePoint(new Point(geometry.Width / 2, geometry.Bottom), guide.Surface);
        var height = guide.Surface.ActualHeight;
        AssertEqual(true, pointer.IsVisible && (atBottom ? tip.Y > height : tip.Y < 0),
            "The guide pointer faces the active section");
        AssertEqual(true, Math.Abs((atBottom ? height - root.Y : root.Y) - 1) <= 0.5,
            "The guide pointer covers the outline at its base");
    }

    private static HwndSource Attach(FrameworkElement content)
    {
        var dpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        var source = new HwndSource(new HwndSourceParameters("Offline guide and input")
        {
            Width = (int)Math.Ceiling(Width * dpi.DpiScaleX), Height = (int)Math.Ceiling(600 * dpi.DpiScaleY),
            WindowStyle = unchecked((int)0x80000000), PositionX = 100, PositionY = 100,
        });
        try
        {
            source.RootVisual = content;
            SettingsLayoutSuite.Layout(content, Width);
            Drain();
            content.UpdateLayout();
            return source;
        }
        catch { source.Dispose(); throw; }
    }

    private static void Invoke(Button button)
    {
        AssertEqual(true, button.IsVisible && button.IsEnabled, "The guide action must be reachable");
        var peer = UIElementAutomationPeer.CreatePeerForElement(button)!;
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        Drain();
    }

    private static Cursor Query(DependencyObject target)
    {
        var args = new QueryCursorEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            { RoutedEvent = Mouse.QueryCursorEvent, Cursor = Cursors.Arrow };
        if (target is UIElement element) element.RaiseEvent(args);
        else ((ContentElement)target).RaiseEvent(args);
        return args.Cursor;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject element)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
}
