using System.Diagnostics;
using System.Windows.Documents;
using System.Windows.Navigation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SettingsCard = iNKORE.UI.WPF.Modern.Controls.SettingsCard;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class SettingsView : UserControl
{
    private static readonly Uri ProjectRepositoryUri = new("https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio");
    private static readonly Uri ApiKeysUri = new("https://fish.audio/app/developers/api-keys/");
    internal Action<ProcessStartInfo> ExternalLinkLauncher { get; set; } = startInfo => Process.Start(startInfo)?.Dispose();

    internal InfoPopover CountPopover { get; }
    internal InfoPopover PermissionPopover { get; }

    public SettingsView()
    {
        InitializeComponent();
        SearchChips.AdjustmentButton = AdjustmentButton;
        CountPopover = new InfoPopover(this, SearchCountInfo, SearchCountPopup, SearchCountHint, SearchCountPointer);
        PermissionPopover = new InfoPopover(this, PermissionHelpToggle, PermissionPopup, PermissionHelp, PermissionPointer, PermissionKeysLink);
        PreviewMouseDown += OnPreviewMouseDown;
        InitializeGuideLayer();
    }

    internal void EnablePageChecks()
    {
        Loaded += (_, _) => CheckVisiblePage();
        IsVisibleChanged += (_, _) => CheckVisiblePage();
        DataContextChanged += (_, _) => CheckVisiblePage();
    }

    private void CheckVisiblePage()
    {
        if (IsLoaded && IsVisible && DataContext is ViewModel.SettingsViewModel model)
            _ = model.CheckOnOpenAsync();
    }

    internal void FitPermissionHelp(bool compact)
    {
        // Spend horizontal padding and list indent before downscaling the paths.
        var padding = compact ? 6 : 12;
        PermissionHelp.Padding = new Thickness(padding, 9, padding, 9);
        EditKeyNumber.Width = CustomizeNumber.Width = SaveKeyNumber.Width = compact ? 16 : 22;
        SpeechGrantPrefix.Width = WalletGrantPrefix.Width = VoiceGrantPrefix.Width = compact ? 14 : 17;
    }

    private void SettingsCard_Initialized(object sender, EventArgs e) =>
        SettingsCardPointerTracking.UseLocalTracking((SettingsCard)sender);

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.FocusedElement is not TextBox) return;
        if (e.OriginalSource is not DependencyObject source) return;
        if (HasInteractiveAncestor(source)) return;
        Keyboard.ClearFocus();
    }

    private static DependencyObject? ParentOf(DependencyObject source) => source switch
    {
        ContentElement content => ContentOperations.GetParent(content) ?? (content as FrameworkContentElement)?.Parent,
        Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(source),
        _ => LogicalTreeHelper.GetParent(source),
    };

    private static bool HasInteractiveAncestor(DependencyObject obj)
    {
        var current = obj;
        while (current is not null)
        {
            if (current is TextBox or PasswordBox or ButtonBase or ComboBox or Slider or Thumb or Hyperlink)
                return true;
            current = ParentOf(current);
        }
        return false;
    }

    private void ProjectRepositoryLink_RequestNavigate(object sender, RequestNavigateEventArgs args) =>
        Navigate(args, ProjectRepositoryUri, "STranslate_Plugin_Tts_FishAudio_RepositoryLink_Failed");

    private void PermissionKeysLink_RequestNavigate(object sender, RequestNavigateEventArgs args) =>
        Navigate(args, ApiKeysUri, "STranslate_Plugin_Tts_FishAudio_Credit_OpenKeysFailed");

    private void Navigate(RequestNavigateEventArgs args, Uri expected, string failureKey)
    {
        args.Handled = true;
        if (args.Uri != expected) return;
        try
        {
            ExternalLinkLauncher(new ProcessStartInfo(expected.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            if (DataContext is ViewModel.SettingsViewModel vm) vm.ReportLinkFailure(failureKey);
        }
    }


    private void VoiceIdInput_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox input)
            e.Handled = !Configuration.SettingsValidation.IsValidVoiceIdDraft(ReplaceSelection(input, e.Text));
    }

    private void Adjustment_Click(object sender, RoutedEventArgs e)
    {
        SearchAdjustments.Toggle();
        e.Handled = true;
    }

    private void SearchPanel_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !SearchAdjustments.IsVisible) return;
        SearchAdjustments.Visibility = Visibility.Collapsed;
        AdjustmentButton.Focus();
        e.Handled = true;
    }

    private void InputClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Control input }) return;
        // Button executes its command after Click. Restore focus after the
        // nonempty-only action has collapsed and the binding has settled.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (input.IsEnabled && input.IsVisible && input is not TextBox { IsReadOnly: true })
                input.Focus();
        }));
    }

    private void VoiceIdInput_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox input || !e.DataObject.GetDataPresent(DataFormats.UnicodeText)
            || e.DataObject.GetData(DataFormats.UnicodeText) is not string text
            || !Configuration.SettingsValidation.IsValidVoiceIdPaste(text)
            || !Configuration.SettingsValidation.IsValidVoiceIdDraft(ReplaceSelection(input, text)))
            e.CancelCommand();
    }

    private static string ReplaceSelection(TextBox input, string replacement) =>
        input.Text.Remove(input.SelectionStart, input.SelectionLength).Insert(input.SelectionStart, replacement);

    private void SearchResultsClearButton_Click(object sender, RoutedEventArgs e)
    {
        // Click precedes command execution. Wait for the removed controls to release focus.
        var owner = DataContext;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(DataContext, owner) || owner is not ViewModel.SettingsViewModel { HasSearched: false }) return;
            VoiceSearchResultsToggle.IsChecked = true;
            if (VoiceSearchInput.IsVisible && VoiceSearchInput.IsEnabled)
                VoiceSearchInput.Focus();
        }));
    }

    private void PageInputBox_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Local filter and summary actions must not submit a pending page draft.
        if ((ReferenceEquals(e.NewFocus, SearchSubmitButton) || ReferenceEquals(e.NewFocus, AdjustmentButton)
                || e.NewFocus is Visual target && (SearchSummary.IsAncestorOf(target)
                    || SearchAdjustments.IsAncestorOf(target) || SearchChips.OwnsPopupFocus(target)))
            && DataContext is ViewModel.SettingsViewModel vm)
            vm.PageInput = vm.SearchPage.ToString();
    }

    private void PageInputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModel.SettingsViewModel vm && vm.CommitPageInputCommand.CanExecute(null))
            vm.CommitPageInputCommand.Execute(null);
    }

    private void FavoritePageInputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModel.SettingsViewModel vm && vm.CommitFavoritePageInputCommand.CanExecute(null))
            vm.CommitFavoritePageInputCommand.Execute(null);
    }
}
