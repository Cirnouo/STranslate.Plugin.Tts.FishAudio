using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.ViewModel;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class SearchFilterChips : UserControl
{
    private const string ResourcePrefix = "STranslate_Plugin_Tts_FishAudio_Search_";
    private static readonly DependencyProperty LocaleProperty = DependencyProperty.Register("Locale", typeof(string),
        typeof(SearchFilterChips), new PropertyMetadata("en", Refresh));
    public static readonly DependencyProperty LanguagesProperty = DependencyProperty.Register(nameof(Languages),
        typeof(IReadOnlyList<string>), typeof(SearchFilterChips), new PropertyMetadata(null, Refresh));
    public static readonly DependencyProperty SortProperty = DependencyProperty.Register(nameof(Sort),
        typeof(string), typeof(SearchFilterChips), new PropertyMetadata("score", Refresh));

    public IReadOnlyList<string>? Languages
    {
        get => (IReadOnlyList<string>?)GetValue(LanguagesProperty);
        set => SetValue(LanguagesProperty, value);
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
        SetResourceReference(LocaleProperty, "STranslate_Plugin_Tts_FishAudio_Languages_UiLocale");
        Loaded += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) MoreFilters.IsChecked = false;
        };
    }

    internal bool IsExpanded => MoreFilters.IsChecked == true;

    internal void SetInlineWidth(double width, bool compact) => Chips.SetInlineWidth(width, compact);

    private void OverflowChanged(object sender, RoutedEventArgs e)
    {
        Chips.InvalidateMeasure();
        if (Parent is SearchSummaryPanel summary) summary.InvalidateMeasure();
    }

    private static void Refresh(DependencyObject owner, DependencyPropertyChangedEventArgs args) =>
        ((SearchFilterChips)owner).Refresh();

    private void Refresh()
    {
        if (Chips is null) return;
        Chips.Children.RemoveRange(0, Chips.Children.Count - 1);
        foreach (var code in Languages ?? [])
        {
            var label = VoiceLanguagePresentation.Describe(code, (string)GetValue(LocaleProperty));
            Add(new SearchLanguageOption(code, label.Name, label.Flag));
        }
        if (Sort is "task_count" or "created_at")
        {
            var key = Sort == "task_count" ? "Popularity" : "CreationTime";
            Add(new SearchLanguageOption(null, TryFindResource(ResourcePrefix + key) as string ?? "", null));
        }
    }

    private void Add(SearchLanguageOption option)
    {
        var action = string.Format(TryFindResource(ResourcePrefix + "Remove") as string ?? "{0}", option.Name);
        var button = new Button { Style = (Style)FindResource("FilterChip"), Content = option, ToolTip = action };
        AutomationProperties.SetName(button, action);
        button.Click += Remove;
        Chips.Children.Insert(Chips.Children.Count - 1, button);
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: SearchLanguageOption option } button
            || DataContext is not SettingsViewModel vm) return;
        var index = Chips.Children.IndexOf(button);
        if (index < 0) return;

        if (option.Code is { } language)
            vm.EditSearchOptions(vm.SearchLanguages.Where(code => code != language), vm.SearchSort);
        else
            vm.EditSearchOptions(vm.SearchLanguages, "score");

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(DataContext, vm) || !vm.IsSearchMode) return;
            var remaining = Chips.Children.Cast<UIElement>().Where(child => child.IsVisible).ToArray();
            if (remaining.Length > 0)
                remaining[Math.Min(index, remaining.Length - 1)].Focus();
            else if (AdjustmentButton is { IsVisible: true } trigger)
                trigger.Focus();
        }));
    }
}
