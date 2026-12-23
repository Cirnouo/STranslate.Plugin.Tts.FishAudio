using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.ViewModel;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class SettingsView
{
    private ScrollViewer? _guideHost;
    private FrameworkElement? _viewport;
    private FrameworkElement? _activeSection;
    private DispatcherOperation? _placement;
    private bool _resetScroll;
    private bool _focusConfirmation;
    private FrameworkElement? _reveal;

    private void InitializeGuideLayer()
    {
        Loaded += (_, _) => RefreshGuide();
        Unloaded += (_, _) =>
        {
            DetachGuide();
            if (DataContext is SettingsViewModel vm) vm.LeaveGuidePage();
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SettingsViewModel old)
            {
                PropertyChangedEventManager.RemoveHandler(old, GuideStateChanged, string.Empty);
                old.LeaveGuidePage();
            }
            if (e.NewValue is SettingsViewModel current)
                PropertyChangedEventManager.AddHandler(current, GuideStateChanged, string.Empty);
            RefreshGuide();
        };
        GuideLayer.SizeChanged += (_, _) => QueuePlacement();
        Guide.SizeChanged += (_, _) => QueuePlacement();
        Guide.RequestBringIntoView += (_, e) => e.Handled = true;
        SettingsContent.GotKeyboardFocus += (_, e) =>
        {
            if (_activeSection is null || e.NewFocus is not FrameworkElement target) return;
            _reveal = target;
            QueuePlacement();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is SettingsViewModel { IsConfirmingSkip: true } vm)
            {
                vm.CancelSkipCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    private void GuideStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SettingsViewModel.GuideStep) or nameof(SettingsViewModel.IsConfirmingSkip)
            or nameof(SettingsViewModel.VoiceId) or nameof(SettingsViewModel.AutoSelectVoice))) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => GuideStateChanged(sender, e)));
            return;
        }
        if (sender is not SettingsViewModel vm || !ReferenceEquals(vm, DataContext)) return;
        if (e.PropertyName == nameof(vm.GuideStep))
        {
            RefreshGuide();
            if (IsLoaded && vm.IsFullEditor) AccountSection.BringIntoView();
        }
        else if (e.PropertyName == nameof(vm.IsConfirmingSkip))
        {
            RefreshGuide(confirmationChanged: true);
        }
        else if (e.PropertyName == nameof(vm.AutoSelectVoice) && vm.IsLanguagePresetsStep)
        {
            Guide.Reset();
            QueuePlacement(reset: true);
        }
        else if (e.PropertyName == nameof(vm.VoiceId) && vm.IsVoiceStep && vm.VoiceId.Length > 0)
        {
            QueuePlacement(reset: true);
        }
    }

    private void RefreshGuide(bool confirmationChanged = false)
    {
        DetachGuide();
        var vm = DataContext as SettingsViewModel;
        var guiding = vm?.IsGuiding == true;
        var active = vm switch
        {
            { IsAccountStep: true } => AccountSection,
            { IsVoiceStep: true } => VoiceSection,
            { IsModelStep: true } => ModelSection,
            { IsAudioStep: true } => AudioSection,
            { IsProsodyStep: true } => ProsodySection,
            { IsGenerationStep: true } => GenerationSection,
            _ => null,
        };
        // Disable whole sections so Tab and access keys cannot reach dimmed controls.
        // Child bindings (including model-specific restrictions) retain their own values.
        foreach (var section in new[] { AccountSection, VoiceSection, ModelSection, AudioSection, ProsodySection, GenerationSection, MiscSection })
            section.IsEnabled = !guiding || (section == active && !vm!.IsConfirmingSkip);
        SettingsContent.Margin = guiding ? new Thickness(8, 22, 8, 22) : default;
        if (!IsLoaded || active is null) return;

        _activeSection = active;
        if (!confirmationChanged) Guide.Reset();
        for (var parent = ParentOf(this); parent is not null; parent = ParentOf(parent))
        {
            if (parent is not ScrollViewer host) continue;
            _guideHost = host;
            _viewport = host.Template?.FindName("PART_ScrollContentPresenter", host) as FrameworkElement ?? host;
            host.ScrollChanged += HostScrolled;
            break;
        }
        _focusConfirmation = confirmationChanged;
        QueuePlacement(reset: !confirmationChanged);
    }

    private void DetachGuide()
    {
        if (_guideHost is not null) _guideHost.ScrollChanged -= HostScrolled;
        _guideHost = null;
        _viewport = null;
        _activeSection = null;
        _placement?.Abort();
        _placement = null;
        _resetScroll = false;
        _focusConfirmation = false;
        _reveal = null;
    }

    private void HostScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, _guideHost)) QueuePlacement();
    }

    private void QueuePlacement(bool reset = false)
    {
        if (_activeSection is null) return;
        _resetScroll |= reset;
        _placement ??= Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PlaceGuide));
    }

    private void PlaceGuide()
    {
        _placement = null;
        if (!IsLoaded || _activeSection is not { } section || DataContext is not SettingsViewModel vm) return;
        var width = GuideLayer.ActualWidth;
        var height = Math.Min(GuideLayer.ActualHeight, _viewport?.ActualHeight ?? GuideLayer.ActualHeight);
        if (width <= 0 || height <= 12) return;

        // Work in the plugin's coordinates. The host may own content before this view.
        var viewport = _viewport?.TranslatePoint(default, GuideLayer).Y ?? 0;
        var above = vm.IsVoiceStep || vm.IsGenerationStep;
        Guide.Fit(width, height, above, vm.IsConfirmingSkip);
        Guide.Measure(new Size(width, height));
        var bubbleHeight = Guide.DesiredSize.Height;
        Canvas.SetLeft(Guide, (width - Guide.DesiredSize.Width) / 2);
        if (_focusConfirmation)
        {
            _focusConfirmation = false;
            if (vm.IsConfirmingSkip) Guide.ContinueGuide.Focus();
            else Guide.SkipGuide.Focus();
        }
        if (vm.IsConfirmingSkip)
        {
            GuideOutline.Visibility = Visibility.Collapsed;
            GuideShade.Data = new RectangleGeometry(new Rect(GuideLayer.RenderSize));
            Canvas.SetTop(Guide, viewport + (height - bubbleHeight) / 2);
            return;
        }

        // Reserve room for the bubble, then let tall groups scroll between their first
        // and last controls using the host's existing scroll viewer.
        const double inset = 22;
        const double gap = 24;
        var sectionY = section.TranslatePoint(default, GuideLayer).Y;
        var spare = _guideHost is null ? 0 : Math.Max(0, height - section.ActualHeight - bubbleHeight - gap - 2 * inset);
        var top = above ? bubbleHeight + 34 : inset + (vm.IsAccountStep ? 0 : Math.Round(spare * .44));
        var bottom = Math.Max(top, height - (above ? inset : bubbleHeight + 35));
        var first = Math.Max(0, sectionY - top);
        var last = Math.Max(first, sectionY + section.ActualHeight - bottom);
        var requested = _resetScroll ? first : viewport;
        if (!_resetScroll && _reveal is { } target && section.IsAncestorOf(target))
        {
            var y = target.TranslatePoint(default, GuideLayer).Y;
            requested = Math.Min(y - top, Math.Max(requested, y + target.ActualHeight - bottom));
        }
        _resetScroll = false;
        _reveal = null;
        var offset = _guideHost is null ? 0 : Math.Clamp(requested, first, last);
        if (_guideHost is { } host && Math.Abs(offset - viewport) > .75)
        {
            // A logical host may measure offsets in items rather than DIPs.
            if (host.CanContentScroll && Math.Abs(host.ViewportHeight - height) > 1)
                GuideLayer.BringIntoView(new Rect(0, offset, width, height));
            else
                host.ScrollToVerticalOffset(host.VerticalOffset + offset - viewport);
        }

        var start = Math.Max(sectionY, offset + top);
        var end = Math.Max(start, Math.Min(sectionY + section.ActualHeight, offset + bottom));
        var hole = new Rect(2, start - 7, Math.Max(0, width - 4), end - start + 14);
        var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
        mask.Children.Add(new RectangleGeometry(new Rect(GuideLayer.RenderSize)));
        mask.Children.Add(new RectangleGeometry(hole, 11, 11));
        GuideShade.Data = mask;
        GuideOutline.Visibility = Visibility.Visible;
        Canvas.SetLeft(GuideOutline, hole.Left);
        Canvas.SetTop(GuideOutline, hole.Top);
        GuideOutline.Width = hole.Width;
        GuideOutline.Height = hole.Height;
        Canvas.SetTop(Guide, above ? start - gap - bubbleHeight : end + gap);
    }
}
