using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static STranslate.Plugin.Tts.FishAudio.View.SettingsOverlayOwnership;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class VoiceProfileControl : UserControl
{
    private const string ResourcePrefix = "STranslate_Plugin_Tts_FishAudio_Profile_";
    public static readonly DependencyProperty LanguageCodeProperty = DependencyProperty.Register(nameof(LanguageCode),
        typeof(string), typeof(VoiceProfileControl), new PropertyMetadata("", LabelsChanged));
    private static readonly DependencyProperty UiLocaleProperty = DependencyProperty.Register("UiLocale",
        typeof(string), typeof(VoiceProfileControl), new PropertyMetadata("en", LabelsChanged));
    private readonly object _token = new();
    private readonly List<ScrollViewer> _scrollOwners = [];
    private readonly PopupScrollbarLane _scrollbar;
    private SettingsViewModel? _editor;
    private FrameworkElement? _owner;
    private Window? _window;
    private bool _adding;
    private double _menuWidth = 302;
    private readonly HashSet<string> _assigned = new(StringComparer.Ordinal);

    public string LanguageCode
    {
        get => (string)GetValue(LanguageCodeProperty);
        set => SetValue(LanguageCodeProperty, value);
    }

    private sealed record LanguageLabel(string Code, string Name, ImageSource? Flag)
    {
        public string NativeName => Code.Length == 0 ? "" : CultureInfo.GetCultureInfo(Code).NativeName;

        public bool Exact(string query) => query.Equals(Code, StringComparison.OrdinalIgnoreCase)
            || query.Equals(CultureInfo.GetCultureInfo(Code).ThreeLetterISOLanguageName, StringComparison.OrdinalIgnoreCase);

        public bool Matches(string query) => Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || NativeName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || CultureInfo.GetCultureInfo(Code).EnglishName.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record ProfileRow(string Code, LanguageLabel Label, bool IsRandom, string Title, string CoverUrl,
        bool IsSelected, bool ShowSeparator);

    internal PopupMaterial Material { get; }

    public VoiceProfileControl() : this(null) { }

    internal VoiceProfileControl(IPopupBackdropApi? backdropApi)
    {
        InitializeComponent();
        _scrollbar = new PopupScrollbarLane(PopupScroll);
        Material = new PopupMaterial(ProfilePopup, PopupSurface, backdropApi, ResourcePrefix + "Switch");
        ProfilePopup.CustomPopupPlacementCallback = (size, target, _) =>
            PopupViewport.Place(ProfileTrigger, PopupSurface, _owner, _scrollOwners, size, target, alignRight: true);
        ProfilePopup.Closed += (_, _) => ReleaseOwnership();
        DataContextChanged += (_, _) => ClosePopup();
        Unloaded += (_, _) => ClosePopup();
        IsVisibleChanged += (_, _) => { if (!IsVisible) ClosePopup(); };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) ClosePopup(); };
        SetResourceReference(UiLocaleProperty, "STranslate_Plugin_Tts_FishAudio_Languages_UiLocale");
        Loaded += (_, _) => RefreshLabels();
    }

    private static void LabelsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((VoiceProfileControl)sender).RefreshLabels();

    private LanguageLabel Label(string code)
    {
        if (code.Length == 0) return new("", Caption("Default"), null);
        var description = VoiceLanguagePresentation.Describe(code, (string)GetValue(UiLocaleProperty));
        return new(code, description.Name, description.Flag);
    }

    private string Caption(string suffix) => TryFindResource(ResourcePrefix + suffix) as string ?? "";

    private void RefreshLabels()
    {
        if (CurrentLabel is null) return;
        CurrentLabel.Content = Label(LanguageCode);
        RefreshProfiles();
    }

    private void RefreshProfiles()
    {
        if (_editor is not { } editor) return;
        var profiles = editor.GetVoiceProfiles().ToArray();
        _assigned.Clear();
        foreach (var entry in profiles)
            if (entry.Language.Length != 0) _assigned.Add(entry.Language);
        var random = TryFindResource("STranslate_Plugin_Tts_FishAudio_RandomVoice") as string ?? "";
        var rows = profiles.Select(p => new ProfileRow(p.Language, Label(p.Language), p.IsRandom,
            p.IsRandom ? random : p.Title, p.CoverUrl, editor.VoiceProfileLanguage == p.Language,
            p.Language.Length == 0 && profiles.Length > 1)).ToArray();
        // Reserve equal removal slots so the avatars line up. Allow 98 DIP for the
        // shell, button, portrait and removal slot, plus 6 for theme insets.
        // Split the remaining width between names and voices at 5:4.
        // Include the 16-DIP flag, its 7-DIP gap, and round out for fractional DPI.
        var nameWidth = rows.Max(row => MeasureText(row.Label.Name, 13)) + 25;
        var textWidth = Math.Max(nameWidth * 9 / 5, (MeasureText(random, 12) + 2) * 9 / 4);
        _menuWidth = Math.Clamp(104 + textWidth + (rows.Length > 5 ? 20 : 0), 302, 400);
        ProfileRows.ItemsSource = rows;
        AddFooter.Visibility = !_adding && _assigned.Count < VoiceSearchCriteria.PresetLanguages.Count
            ? Visibility.Visible : Visibility.Collapsed;
        if (_adding) FilterLanguages();
        else
        {
            PopupViewport.InvalidateItemsMeasure(ProfileRows, PopupScroll);
            Reposition();
        }
    }

    private double MeasureText(string caption, double fontSize)
    {
        var text = new TextBlock { Text = caption, FontSize = fontSize, FontFamily = ProfileTrigger.FontFamily };
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(text.DesiredSize.Width);
    }

    private void SetAdding(bool adding)
    {
        if (_adding != adding) _scrollbar.ResetForPageChange();
        _adding = adding;
        SearchHeader.Visibility = AvailableRows.Visibility = adding ? Visibility.Visible : Visibility.Collapsed;
        ProfileRows.Visibility = adding ? Visibility.Collapsed : Visibility.Visible;
        LanguageSearch.Clear();
        RefreshProfiles();
        PopupScroll.ScrollToTop();
        if (!ProfilePopup.IsOpen) return;
        if (adding)
        {
            // Resolve the new page's native scrollbar inset before the first frame.
            // The profile page already does this while locating its focus target.
            PopupSurface.UpdateLayout();
            LanguageSearch.Focus();
        }
        else FocusCurrentProfile();
    }

    private void Filter_Changed(object sender, TextChangedEventArgs args)
    {
        if (_adding) FilterLanguages();
    }

    private void FilterLanguages()
    {
        var query = LanguageSearch.Text.Trim();
        // An exact code identifies one language. Never let Enter turn a duplicate
        // "en" into an unrelated partial match such as "French".
        var languages = VoiceSearchCriteria.PresetLanguages.Select(Label).ToArray();
        var exact = languages.FirstOrDefault(label => label.Exact(query));
        LanguageLabel[] matches = exact is null ? languages.Where(label => label.Matches(query)).ToArray() : [exact];
        var available = matches.Where(label => !_assigned.Contains(label.Code)).ToArray();
        AvailableRows.ItemsSource = available;
        PopupViewport.InvalidateItemsMeasure(AvailableRows, PopupScroll);
        LanguageStatus.Text = available.Length > 0
            ? string.Format(CultureInfo.CurrentCulture, Caption("Available"), available.Length)
            : Caption(matches.Length == 0 ? "NoMatch" : "AlreadyAdded");
        PopupScroll.ScrollToTop();
        Reposition();
    }

    private void Profile_Click(object sender, RoutedEventArgs args)
    {
        if (ProfilePopup.IsOpen) ClosePopup(true);
        else OpenPopup();
        args.Handled = true;
    }

    private void AddLanguage_Click(object sender, RoutedEventArgs args) => SetAdding(true);
    private void Back_Click(object sender, RoutedEventArgs args) => SetAdding(false);

    private void SelectProfile_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string code } && _editor?.SelectVoiceProfile(code) == true)
            ClosePopup(true);
    }

    private void CreateProfile_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string code }) CreateProfile(code);
    }

    private void CreateProfile(string code)
    {
        if (_editor?.AddVoiceProfile(code) == true) SetAdding(false);
    }

    private void Remove_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string code } && _editor?.RemoveVoiceProfile(code) == true)
            FocusCurrentProfile();
    }

    private IEnumerable<Button> NavigationButtons()
    {
        PopupSurface.UpdateLayout();
        var rows = _adding ? AvailableRows : ProfileRows;
        foreach (var item in rows.Items)
        {
            if (rows.ItemContainerGenerator.ContainerFromItem(item) is ContentPresenter presenter
                && presenter.ContentTemplate?.FindName(_adding ? "CreateProfileButton" : "SelectProfileButton", presenter) is Button button)
                yield return button;
        }
        if (AddFooter.IsVisible) yield return AddLanguageButton;
    }

    private void FocusCurrentProfile()
    {
        var button = NavigationButtons().FirstOrDefault(b => b.Tag as string == _editor?.VoiceProfileLanguage);
        button?.Focus();
        button?.BringIntoView();
    }

    private void Popup_KeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && (args.Source == LanguageSearch || LanguageSearch.IsKeyboardFocusWithin))
        {
            if (AvailableRows.Items.Count > 0 && AvailableRows.Items[0] is LanguageLabel first)
                CreateProfile(first.Code);
            args.Handled = true;
        }
        else if (args.Key is Key.Up or Key.Down)
        {
            var buttons = NavigationButtons().ToList();
            if (buttons.Count != 0)
            {
                // Selection and removal are sibling actions on the same navigable row.
                var current = args.OriginalSource is Button { DataContext: ProfileRow row }
                    ? buttons.FindIndex(b => ReferenceEquals(b.DataContext, row))
                    : buttons.FindIndex(b => b.IsKeyboardFocusWithin);
                var next = args.Key == Key.Down ? (current + 1) % buttons.Count : current <= 0 ? buttons.Count - 1 : current - 1;
                buttons[next].Focus();
                buttons[next].BringIntoView();
            }
            args.Handled = true;
        }
    }

    internal void OpenPopup()
    {
        if (_editor is not null || !IsEnabled || !IsLoaded || !IsVisible || DataContext is not SettingsViewModel editor) return;
        _editor = editor;
        try
        {
            SetAdding(false);
            _owner = FindOwner(this);
            _window = Window.GetWindow(this);
            Acquire(_owner, _token, () => ClosePopup());
            _owner.SizeChanged += OwnerSizeChanged;
            foreach (var viewer in Ancestors(this).OfType<ScrollViewer>())
            {
                _scrollOwners.Add(viewer);
                viewer.ScrollChanged += OwnerScrollChanged;
                viewer.SizeChanged += OwnerSizeChanged;
            }
            if (_window is not null)
            {
                _window.LocationChanged += WindowLocationChanged;
                _window.SizeChanged += OwnerSizeChanged;
                _window.Deactivated += WindowDeactivated;
            }
            editor.VoiceProfilesChanged += RefreshProfiles;
            InputManager.Current.PreProcessInput += ObserveInput;
            if (!PreparePopupBounds()) { ReleaseOwnership(); return; }
            _scrollbar.Begin();
            Material.Begin();
            ProfilePopup.IsOpen = true;
            if (PresentationSource.FromVisual(PopupSurface) is null || !PreparePopupBounds()) { ClosePopup(); return; }
            FocusCurrentProfile();
        }
        catch
        {
            try { ClosePopup(); } catch { }
            throw;
        }
    }

    internal void ClosePopup(bool restoreFocus = false)
    {
        if (_editor is null) return;
        ProfilePopup.IsOpen = false;
        ReleaseOwnership();
        if (restoreFocus && ProfileTrigger.IsLoaded && ProfileTrigger.IsVisible) ProfileTrigger.Focus();
    }

    private void ReleaseOwnership()
    {
        if (_editor is null) return;
        _editor.VoiceProfilesChanged -= RefreshProfiles;
        _editor = null;
        InputManager.Current.PreProcessInput -= ObserveInput;
        foreach (var viewer in _scrollOwners)
        {
            viewer.ScrollChanged -= OwnerScrollChanged;
            viewer.SizeChanged -= OwnerSizeChanged;
        }
        _scrollOwners.Clear();
        if (_window is not null)
        {
            _window.LocationChanged -= WindowLocationChanged;
            _window.SizeChanged -= OwnerSizeChanged;
            _window.Deactivated -= WindowDeactivated;
            _window = null;
        }
        if (_owner is not null)
        {
            _owner.SizeChanged -= OwnerSizeChanged;
            Release(_owner, _token);
            _owner = null;
        }
        _scrollbar.End();
        Material.End();
        _adding = false;
        ProfileRows.ItemsSource = AvailableRows.ItemsSource = null;
        LanguageSearch.Clear();
    }

    private void ObserveInput(object sender, PreProcessInputEventArgs args)
    {
        if (args.StagingItem.Input is KeyEventArgs { Key: Key.Escape, Handled: false } key
            && (key.RoutedEvent == Keyboard.PreviewKeyDownEvent || key.RoutedEvent == Keyboard.KeyDownEvent))
        {
            if (_adding) SetAdding(false);
            else ClosePopup(true);
            key.Handled = true;
        }
        else if (args.StagingItem.Input is MouseButtonEventArgs mouse
            && (mouse.RoutedEvent == Mouse.PreviewMouseDownEvent || mouse.RoutedEvent == Mouse.MouseDownEvent)
            && (mouse.OriginalSource ?? Mouse.DirectlyOver) is DependencyObject source
            && !IsWithin(source, ProfileTrigger) && !IsWithin(source, PopupSurface)) ClosePopup();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Reposition();
    }

    private void WindowDeactivated(object? sender, EventArgs args) => ClosePopup();
    private void WindowLocationChanged(object? sender, EventArgs args) => Reposition();
    private void OwnerSizeChanged(object sender, SizeChangedEventArgs args) => Reposition();

    private void OwnerScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (args.OriginalSource is ScrollViewer viewer && _scrollOwners.Contains(viewer)
            && (args.VerticalChange != 0 || args.HorizontalChange != 0)) ClosePopup();
    }

    private bool PreparePopupBounds() => PopupViewport.Prepare(ProfileTrigger, _owner, _scrollOwners,
        PopupSurface, PopupScroll, [BackButton, AddLanguageButton], _menuWidth, 248, alignRight: true);

    private void Reposition()
    {
        if (ProfilePopup?.IsOpen != true || _owner is null) return;
        if (!PreparePopupBounds()) { ClosePopup(); return; }
        ProfilePopup.HorizontalOffset = ProfilePopup.HorizontalOffset == 0 ? .01 : 0;
    }
}
