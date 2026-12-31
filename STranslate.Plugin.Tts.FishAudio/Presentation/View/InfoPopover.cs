using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace STranslate.Plugin.Tts.FishAudio.View;

internal sealed class InfoPopover
{
    private readonly SettingsView _view;
    private ToggleButton _trigger;
    private readonly Popup _popup;
    private readonly UIElement _pointer;
    private readonly Hyperlink? _link;
    private Window? _window;
    private Point _anchor;
    private ITimer? _deadline;
    private object? _opening;

    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    internal InfoPopover(SettingsView view, ToggleButton trigger, Popup popup, UIElement pointer, Hyperlink? link = null)
    {
        _view = view;
        _trigger = trigger;
        _popup = popup;
        _pointer = pointer;
        _link = link;
        if (link is not null)
        {
            popup.Child.MouseEnter += (_, _) => Pause();
            popup.Child.MouseLeave += (_, _) => Resume();
            popup.Child.IsKeyboardFocusWithinChanged += (_, _) => Resume();
            link.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Tab) args.Handled = _trigger.Focus();
            };
        }
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Closed += (_, _) => Close();
        AttachTrigger(trigger);
    }

    internal void AttachTrigger(ToggleButton trigger)
    {
        trigger.Checked += (_, _) => Open(trigger);
        trigger.Unchecked += (_, _) => CloseFor(trigger);
        trigger.IsVisibleChanged += (_, _) => { if (!trigger.IsVisible) CloseFor(trigger); };
        trigger.Unloaded += (_, _) => CloseFor(trigger);
        trigger.DataContextChanged += (_, _) => CloseFor(trigger);
        if (_link is not null)
            trigger.PreviewKeyDown += (_, args) =>
            {
                if (trigger == _trigger && _popup.IsOpen && args.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
                    args.Handled = _link.Focus();
            };
    }

    private void CloseFor(ToggleButton trigger)
    {
        if (trigger == _trigger) Close();
    }

    private Rect Bounds() => PopupViewport.VisibleBounds(_trigger, _view,
        SettingsOverlayOwnership.Ancestors(_trigger).OfType<ScrollViewer>());

    private void Open(ToggleButton trigger)
    {
        if (_opening is not null && trigger == _trigger) return;
        Close();
        _trigger = trigger;
        if (_popup.PlacementTarget != trigger) _popup.PlacementTarget = trigger;
        if (!_trigger.IsLoaded || !_trigger.IsVisible || Bounds() is not { IsEmpty: false } bounds)
        {
            _trigger.IsChecked = false;
            return;
        }

        var opening = new object();
        SettingsOverlayOwnership.Acquire(_view, opening, Close);
        _opening = opening;
        try
        {
            _anchor = _trigger.PointToScreen(default);
            _window = Window.GetWindow(_trigger);
            if (_window is not null)
            {
                _window.Deactivated += Dismiss;
                _window.LocationChanged += Dismiss;
            }
            _trigger.LayoutUpdated += CheckAnchor;
            InputManager.Current.PreProcessInput += ObserveInput;
            _popup.MaxWidth = Math.Min(336, bounds.Width / PopupViewport.ScreenScale(_trigger).DpiScaleX);
            _popup.IsOpen = true;
            if (_opening != opening) return;

            Resume();
        }
        catch
        {
            try { Close(); } catch { }
            throw;
        }
    }

    private void Pause()
    {
        _deadline?.Dispose();
        _deadline = null;
    }

    private void Resume()
    {
        Pause();
        if (_opening is null || _link is not null && (_popup.Child.IsMouseOver || _popup.Child.IsKeyboardFocusWithin)) return;
        // Ignore timeouts already queued before a hover, focus change or reopening.
        ITimer? timer = null;
        _deadline = timer = Clock.CreateTimer(_ => _trigger.Dispatcher.InvokeAsync(() =>
        {
            if (_deadline == timer) Close();
        }), null, TimeSpan.FromSeconds(6), Timeout.InfiniteTimeSpan);
    }

    private void Dismiss(object? sender, EventArgs args) => Close();

    private void CheckAnchor(object? sender, EventArgs args)
    {
        if (!_trigger.IsVisible || PresentationSource.FromVisual(_trigger) is null
            || _trigger.PointToScreen(default) != _anchor) Close();
    }

    private void Close()
    {
        if (_opening is not { } opening) return;
        _opening = null;
        _trigger.LayoutUpdated -= CheckAnchor;
        InputManager.Current.PreProcessInput -= ObserveInput;
        if (_window is not null)
        {
            _window.Deactivated -= Dismiss;
            _window.LocationChanged -= Dismiss;
            _window = null;
        }
        SettingsOverlayOwnership.Release(_view, opening);
        Pause();
        _trigger.IsChecked = false;
        _popup.IsOpen = false;
    }

    private void ObserveInput(object sender, PreProcessInputEventArgs args)
    {
        if (args.StagingItem.Input is KeyEventArgs { Key: Key.Escape } key
            && (key.RoutedEvent == Keyboard.PreviewKeyDownEvent || key.RoutedEvent == Keyboard.KeyDownEvent))
        {
            var returnFocus = _popup.Child.IsKeyboardFocusWithin;
            Close();
            if (returnFocus && _trigger.IsVisible) _trigger.Focus();
            key.Handled = true;
        }
        else if (args.StagingItem.Input is MouseButtonEventArgs mouse
            && (mouse.RoutedEvent == Mouse.PreviewMouseDownEvent || mouse.RoutedEvent == Mouse.MouseDownEvent)
            && (mouse.OriginalSource ?? Mouse.DirectlyOver) is DependencyObject source
            && !SettingsOverlayOwnership.IsWithin(source, _trigger)
            && (_link is null || !_popup.Child.IsMouseOver && !SettingsOverlayOwnership.IsWithin(source, _popup.Child))) Close();
    }

    private CustomPopupPlacement[] Place(Size size, Size target, Point offset)
    {
        if (_opening is null || PresentationSource.FromVisual(_trigger) is null) return [];
        // Open away from the other permission button when both placements fit.
        var preferAbove = _trigger == _view.SpeechHelpToggle && _view.BalanceHelpToggle.IsVisible;
        var placements = PopupViewport.PlaceWithinBounds(_trigger, size, target, false, Bounds(), preferAbove);
        if (placements.Length == 0) return placements;
        var point = placements[0].Point;
        var dpi = PopupViewport.ScreenScale(_trigger);
        var width = size.Width / dpi.DpiScaleX;
        var center = Math.Clamp((target.Width / 2 - point.X) / dpi.DpiScaleX, 19, Math.Max(19, width - 19));
        var above = point.Y < 0;
        _pointer.RenderTransform = new MatrixTransform(1, 0, 0, above ? -1 : 1,
            center - 6, above ? size.Height / dpi.DpiScaleY - 1 : 1);
        return placements;
    }
}
