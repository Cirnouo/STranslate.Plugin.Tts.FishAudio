using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class SearchFilterChips : UserControl
{
    private const int MaximumInlineCount = 3;
    private readonly PillOverflowPopup _overflow;
    private readonly List<SearchFilterOption> _options = [];
    private int _inlineCount = -1;
    private double[]? _naturalWidths;
    private const string ResourcePrefix = "STranslate_Plugin_Tts_FishAudio_Search_";
    private static readonly DependencyProperty LocaleProperty = DependencyProperty.Register("Locale", typeof(string),
        typeof(SearchFilterChips), new PropertyMetadata("en", Refresh));
    public static readonly DependencyProperty LanguagesProperty = DependencyProperty.Register(nameof(Languages),
        typeof(IReadOnlyList<string>), typeof(SearchFilterChips), new PropertyMetadata(null, Refresh));
    public static readonly DependencyProperty VoiceTagProperty = DependencyProperty.Register(nameof(VoiceTag),
        typeof(string), typeof(SearchFilterChips), new PropertyMetadata(null, Refresh));
    public static readonly DependencyProperty SortProperty = DependencyProperty.Register(nameof(Sort),
        typeof(string), typeof(SearchFilterChips), new PropertyMetadata("score", Refresh));

    public IReadOnlyList<string>? Languages
    {
        get => (IReadOnlyList<string>?)GetValue(LanguagesProperty);
        set => SetValue(LanguagesProperty, value);
    }

    public string? VoiceTag
    {
        get => (string?)GetValue(VoiceTagProperty);
        set => SetValue(VoiceTagProperty, value);
    }

    public string Sort
    {
        get => (string)GetValue(SortProperty);
        set => SetValue(SortProperty, value);
    }

    internal Button? AdjustmentButton { get; set; }

    public SearchFilterChips()
    {
        InitializeComponent();
        _overflow = new PillOverflowPopup(this, MoreFilters, FilterPopup, PopupSurface, PopupScroll, RemainingCount,
            ResourcePrefix + "SelectedFilters", () => _inlineCount >= 0 && _options.Count > _inlineCount);
        FilterPopup.Opened += (_, _) => QueuePopupFocus(0);
        SetResourceReference(LocaleProperty, "STranslate_Plugin_Tts_FishAudio_Languages_UiLocale");
        Loaded += (_, _) => Refresh();
    }

    internal bool IsExpanded => _overflow.IsPopupOpen;
    internal double OverflowOnlyWidth { get; private set; }
    internal bool OwnsPopupFocus(Visual target) => IsExpanded && PopupSurface.IsAncestorOf(target);

    private static void Refresh(DependencyObject owner, DependencyPropertyChangedEventArgs args) =>
        ((SearchFilterChips)owner).Refresh();

    private void Refresh()
    {
        if (Chips is null) return;
        _options.Clear();
        _naturalWidths = null;
        _inlineCount = -1;
        Chips.Children.RemoveRange(0, Chips.Children.Count - 1);
        foreach (var code in Languages ?? [])
        {
            var label = VoiceLanguagePresentation.Describe(code, (string)GetValue(LocaleProperty));
            Add(new SearchFilterOption(code, label.Name, label.Flag));
        }
        if (VoiceTag is VoiceTagMetadata.Male or VoiceTagMetadata.Female)
        {
            var key = VoiceTag == VoiceTagMetadata.Male ? "Male" : "Female";
            Add(new SearchFilterOption(null, TryFindResource(ResourcePrefix + key) as string ?? "", null, VoiceTag));
        }
        if (Sort is "task_count" or "created_at")
        {
            var key = Sort == "task_count" ? "Popularity" : "CreationTime";
            Add(new SearchFilterOption(null, TryFindResource(ResourcePrefix + key) as string ?? "", null));
        }
        InvalidateMeasure();
    }

    private void Add(SearchFilterOption option)
    {
        _options.Add(option);
        if (_options.Count <= MaximumInlineCount)
            Chips.Children.Insert(Chips.Children.Count - 1, CreateChip(option, "FilterChip"));
    }

    private ContentControl CreateChip(SearchFilterOption option, string style)
    {
        var action = string.Format(TryFindResource(ResourcePrefix + "Remove") as string ?? "{0}", option.Name);
        var chip = new ContentControl { Style = (Style)FindResource(style), Content = option, Tag = action };
        chip.AddHandler(Button.ClickEvent, new RoutedEventHandler(Remove));
        return chip;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _naturalWidths = null;
        InvalidateMeasure();
        _overflow.Reposition();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);
        if (args.Property == FontFamilyProperty || args.Property == FontWeightProperty
            || args.Property == FontStyleProperty || args.Property == FontStretchProperty)
        {
            _naturalWidths = null;
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Chips is not null)
        {
            FilterIndicator.Measure(new Size(double.PositiveInfinity, constraint.Height));
            FitInlinePrefix(Math.Max(0, constraint.Width - FilterIndicator.DesiredSize.Width));
        }
        return base.MeasureOverride(constraint);
    }

    private void FitInlinePrefix(double available)
    {
        if (_naturalWidths is null)
        {
            _naturalWidths = new double[Chips.Children.Count - 1];
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            for (var i = 0; i < _naturalWidths.Length; i++)
            {
                var chip = (ContentControl)Chips.Children[i];
                chip.Visibility = Visibility.Visible;
                chip.Width = double.NaN;
                chip.Margin = default;
                chip.Measure(new Size(double.PositiveInfinity, 20.5));
                _naturalWidths[i] = Math.BitIncrement(Math.Ceiling(chip.DesiredSize.Width * scale) / scale);
            }
        }

        var count = _naturalWidths.Length;
        var width = _naturalWidths.Sum();
        for (; count >= 0; count--)
        {
            var more = _overflow.MeasureOverflow(_options.Count - count);
            var gaps = more > 0 ? count : count - 1;
            if (count == 0 || width + 4 * gaps + more <= available + .0000001)
            {
                OverflowOnlyWidth = count == 0 ? FilterIndicator.DesiredSize.Width + more : 0;
                break;
            }
            width -= _naturalWidths[count - 1];
        }
        var remaining = _options.Count - count;
        for (var i = 0; i < _naturalWidths.Length; i++)
        {
            var chip = (ContentControl)Chips.Children[i];
            chip.Width = _naturalWidths[i];
            chip.Margin = new Thickness(0, 0, i < _options.Count - 1 ? 4 : 0, 0);
            chip.Visibility = i < count ? Visibility.Visible : Visibility.Collapsed;
        }

        MoreFilters.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_inlineCount == count) return;
        // A resize keeps the focused condition. A draft edit rebuilds the list
        // and the removal handler chooses its new neighbor after layout.
        var focused = _inlineCount < 0 ? null : PopupPanel.Children.OfType<ContentControl>()
            .FirstOrDefault(chip => chip.IsKeyboardFocusWithin);
        var focusIndex = focused is null ? -1 : _inlineCount + PopupPanel.Children.IndexOf(focused);
        _inlineCount = count;
        var caption = TryFindResource(ResourcePrefix + "ShowMoreFilters") as string ?? "{0}";
        var action = string.Format(caption, remaining);
        AutomationProperties.SetName(MoreFilters, action);
        MoreFilters.ToolTip = action;
        RemainingCount.Text = remaining.ToString(CultureInfo.InvariantCulture);
        PopupPanel.Children.Clear();
        foreach (var option in _options.Skip(count)) PopupPanel.Children.Add(CreateChip(option, "PopupFilterChip"));
        if (remaining == 0) _overflow.ClosePopup();
        else if (IsExpanded)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(_overflow.Reposition));
            if (focusIndex >= 0) QueuePopupFocus(Math.Max(0, focusIndex - count));
        }
    }

    private void QueuePopupFocus(int index) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
    {
        if (IsExpanded && PopupPanel.Children.Count > 0)
            FocusAction(PopupPanel.Children[Math.Min(index, PopupPanel.Children.Count - 1)]);
    }));

    private static void FocusAction(UIElement target)
    {
        if (target is LanguageMoreButton more) more.Focus();
        else if (target is ContentControl chip && chip.Template.FindName("RemoveFilter", chip) is Button remove)
            remove.Focus();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (sender is not ContentControl { Content: SearchFilterOption option } chip
            || e.OriginalSource is not Button { Name: "RemoveFilter" } remove || !ReferenceEquals(remove.TemplatedParent, chip)
            || DataContext is not SettingsViewModel vm) return;
        var index = Chips.Children.IndexOf(chip);
        var popupIndex = PopupPanel.Children.IndexOf(chip);
        if (index < 0 && (popupIndex < 0 || !IsExpanded)) return;

        if (option.Code is { } language)
            vm.EditSearchOptions(vm.SearchLanguages.Where(code => code != language), vm.SearchSort, vm.SearchTag);
        else if (option.VoiceTag is not null)
            vm.EditSearchOptions(vm.SearchLanguages, vm.SearchSort, tag: null);
        else
            vm.EditSearchOptions(vm.SearchLanguages, "score", vm.SearchTag);

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(DataContext, vm) || !vm.IsSearchMode) return;
            if (popupIndex >= 0 && IsExpanded && PopupPanel.Children.Count > 0)
            {
                FocusAction(PopupPanel.Children[Math.Min(popupIndex, PopupPanel.Children.Count - 1)]);
                return;
            }
            var remaining = Chips.Children.Cast<UIElement>().Where(child => child.IsVisible).ToArray();
            if (remaining.Length > 0)
                FocusAction(remaining[popupIndex >= 0 ? remaining.Length - 1 : Math.Min(index, remaining.Length - 1)]);
            else if (AdjustmentButton is { IsVisible: true } trigger)
                trigger.Focus();
        }));
    }
}
