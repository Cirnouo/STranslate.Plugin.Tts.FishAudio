using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.ViewModel;

namespace STranslate.Plugin.Tts.FishAudio.View;

internal sealed record SearchFilterOption(string? Code, string Name, ImageSource? Flag, string? VoiceTag = null);

public partial class SearchAdjustmentControl : UserControl
{
    private readonly Dictionary<string, ToggleButton> _languageTiles = new(StringComparer.Ordinal);
    private static readonly DependencyProperty UiLocaleProperty = DependencyProperty.Register("UiLocale", typeof(string),
        typeof(SearchAdjustmentControl), new PropertyMetadata("en", LabelsChanged));
    private static readonly DependencyProperty AllCaptionProperty = DependencyProperty.Register("AllCaption", typeof(string),
        typeof(SearchAdjustmentControl), new PropertyMetadata("", LabelsChanged));
    private bool _updatingTiles;

    public SearchAdjustmentControl()
    {
        InitializeComponent();
        SetResourceReference(UiLocaleProperty, "STranslate_Plugin_Tts_FishAudio_Languages_UiLocale");
        SetResourceReference(AllCaptionProperty, "STranslate_Plugin_Tts_FishAudio_Search_AllLanguages");
        DataContextChanged += (_, _) => Visibility = Visibility.Collapsed;
        Unloaded += (_, _) => Visibility = Visibility.Collapsed;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) Visibility = Visibility.Collapsed;
        };
        RefreshLabels();
    }

    private static void LabelsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SearchAdjustmentControl)sender).RefreshLabels();

    private void RefreshLabels()
    {
        if (LanguageTiles is null) return;
        var locale = (string)GetValue(UiLocaleProperty);
        var options = new List<SearchFilterOption> { new(null, (string)GetValue(AllCaptionProperty), null) };
        foreach (var code in VoiceSearchCriteria.PresetLanguages)
        {
            var label = VoiceLanguagePresentation.Describe(code, locale);
            options.Add(new(code, label.Name, label.Flag));
        }
        foreach (var option in options)
        {
            var code = option.Code ?? "";
            if (!_languageTiles.TryGetValue(code, out var tile))
            {
                tile = new ToggleButton { Tag = code, Style = (Style)FindResource("LanguageTileStyle") };
                tile.Checked += Option_Changed;
                tile.Unchecked += Option_Changed;
                _languageTiles.Add(code, tile);
                LanguageTiles.Children.Add(tile);
            }
            tile.Content = option;
            tile.ToolTip = option.Name;
            AutomationProperties.SetName(tile, option.Name);
        }
    }

    private void Option_Changed(object sender, RoutedEventArgs args)
    {
        if (_updatingTiles || !IsVisible || DataContext is not SettingsViewModel vm) return;
        args.Handled = true;
        // Synchronizing All and the individual marks must not submit intermediate selections.
        var allLanguages = sender == _languageTiles[""];
        string[] languages = allLanguages ? [] : VoiceSearchCriteria.PresetLanguages
            .Where(code => _languageTiles[code].IsChecked == true).ToArray();
        var sort = PopularityRadio.IsChecked == true ? "task_count" : CreationRadio.IsChecked == true ? "created_at" : "score";
        var tag = MaleRadio.IsChecked == true ? VoiceTagMetadata.Male : FemaleRadio.IsChecked == true ? VoiceTagMetadata.Female : null;
        UpdateLanguageTiles(languages);
        if (tag != vm.SearchTag || sort != vm.SearchSort || !languages.SequenceEqual(vm.SearchLanguages))
            vm.EditSearchOptions(languages, sort, tag);
    }

    private void UpdateLanguageTiles(IReadOnlyList<string> languages)
    {
        _updatingTiles = true;
        try
        {
            foreach (var (code, tile) in _languageTiles)
                tile.IsChecked = code.Length == 0 ? languages.Count == 0 : languages.Contains(code);
        }
        finally { _updatingTiles = false; }
    }

    internal void Toggle()
    {
        if (IsVisible)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        if (DataContext is not SettingsViewModel vm) return;

        // Restore the current selections before making change handlers active.
        UpdateLanguageTiles(vm.SearchLanguages);
        AllTagsRadio.IsChecked = vm.SearchTag is null;
        MaleRadio.IsChecked = vm.SearchTag == VoiceTagMetadata.Male;
        FemaleRadio.IsChecked = vm.SearchTag == VoiceTagMetadata.Female;
        RelevanceRadio.IsChecked = vm.SearchSort == "score";
        PopularityRadio.IsChecked = vm.SearchSort == "task_count";
        CreationRadio.IsChecked = vm.SearchSort == "created_at";
        Visibility = Visibility.Visible;
        if (InputManager.Current.MostRecentInputDevice is KeyboardDevice)
            _languageTiles[""].Focus();
    }
}
