using System.ComponentModel;
using System.Windows.Threading;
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
    internal Action<ProcessStartInfo> RepositoryLinkLauncher { get; set; } = startInfo => Process.Start(startInfo)?.Dispose();

    public SettingsView()
    {
        InitializeComponent();
        PreviewMouseDown += OnPreviewMouseDown;
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ViewModel.SettingsViewModel old)
            {
                PropertyChangedEventManager.RemoveHandler(old, GuideStateChanged, string.Empty);
                old.StopGuideAudio();
            }
            if (e.NewValue is ViewModel.SettingsViewModel current)
                PropertyChangedEventManager.AddHandler(current, GuideStateChanged, string.Empty);
            ResetSample();
        };
        Unloaded += (_, _) =>
        {
            if (DataContext is ViewModel.SettingsViewModel { IsGuiding: true } vm)
            {
                vm.StopGuideAudio();
                vm.CancelSkipCommand.Execute(null);
                ResetSample();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is ViewModel.SettingsViewModel { IsConfirmingSkip: true } vm)
            {
                vm.CancelSkipCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    private void ResetSample() =>
        GuideSample.SetResourceReference(TextBox.TextProperty, "STranslate_Plugin_Tts_FishAudio_Guide_Sample");

    private void GuideNavigation_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 520;
        Grid.SetColumnSpan(GuideHeading, narrow ? 2 : 1);
        Grid.SetRow(GuideActions, narrow ? 1 : 0);
        Grid.SetColumn(GuideActions, narrow ? 0 : 1);
        Grid.SetColumnSpan(GuideActions, narrow ? 2 : 1);
        GuideActions.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
    }

    private void GuideStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ViewModel.SettingsViewModel vm) return;
        var changedStep = e.PropertyName == nameof(vm.GuideStep);
        var applied = e.PropertyName == nameof(vm.VoiceId) && vm.IsVoiceStep && vm.VoiceId.Length > 0;
        var confirming = e.PropertyName == nameof(vm.IsConfirmingSkip);
        if (!changedStep && !applied && !confirming) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsLoaded || !ReferenceEquals(DataContext, vm)) return;
            if (vm.IsFullEditor)
            {
                ResetSample();
                AccountSection.BringIntoView();
                return;
            }
            if (confirming)
            {
                if (vm.IsConfirmingSkip) ContinueGuide.Focus();
                else SkipGuide.Focus();
            }
            GuideHeader.BringIntoView();
        }));
    }

    private void SettingsCard_Initialized(object sender, EventArgs e) =>
        SettingsCardPointerTracking.UseLocalTracking((SettingsCard)sender);

    private void ValidationCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;

        // Stable hosts reserve more header space than the SDK theme. Leave
        // room for the full timeout range before wrapping a feedback group.
        var compact = e.NewSize.Width <= 360;
        ValidateButton.MinWidth = compact ? 60 : 74;
        var padding = compact ? 5 : 8;
        ValidateButton.Padding = ValidationSuccess.Padding = new Thickness(padding, 4, padding, 4);
        ValidateButton.Margin = ValidationSuccess.Margin = new Thickness(0, 6, compact ? 6 : 12, 0);
    }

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

    private void ProjectRepositoryLink_RequestNavigate(object sender, RequestNavigateEventArgs args)
    {
        args.Handled = true;
        if (args.Uri != ProjectRepositoryUri) return;
        try
        {
            RepositoryLinkLauncher(new ProcessStartInfo(ProjectRepositoryUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            if (DataContext is ViewModel.SettingsViewModel vm) vm.ReportRepositoryLinkFailure();
        }
    }

    private void LatencyOptions_TargetUpdated(object sender, DataTransferEventArgs e)
    {
        if (sender is not ComboBox combo || !ReferenceEquals(e.TargetObject, combo)
            || e.Property != ItemsControl.ItemsSourceProperty || combo.DataContext is not ViewModel.SettingsViewModel viewModel)
            return;

        // Replacing the items can clear the selector even when the binding has transferred the effective value.
        var index = combo.Items.IndexOf(viewModel.EffectiveLatency);
        if (index >= 0 && combo.SelectedIndex != index)
            combo.SetCurrentValue(Selector.SelectedIndexProperty, index);
    }

    private void VoiceIdInput_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox input)
            e.Handled = !Configuration.SettingsValidation.IsValidVoiceIdDraft(ReplaceSelection(input, e.Text));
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
