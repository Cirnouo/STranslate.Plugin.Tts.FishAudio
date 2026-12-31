using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace STranslate.Plugin.Tts.FishAudio.View;

internal sealed class SearchCountPopover
{
    private readonly SettingsView _view;
    private readonly ToggleButton _trigger;
    private readonly Popup _popup;
    private Window? _window;
    private Point _anchor;
    private ITimer? _deadline;
    private object? _opening;

    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    internal SearchCountPopover(SettingsView view)
    {
        _view = view;
        _trigger = view.SearchCountInfo;
        _popup = view.SearchCountPopup;
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Closed += (_, _) => Close();
        _trigger.Checked += (_, _) => Open();
        _trigger.Unchecked += (_, _) => Close();
        _trigger.IsVisibleChanged += (_, _) => { if (!_trigger.IsVisible) Close(); };
        _trigger.Unloaded += (_, _) => Close();
        _trigger.DataContextChanged += (_, _) => Close();
    }

    private Rect Bounds() => PopupViewport.VisibleBounds(_trigger, _view,
        SettingsOverlayOwnership.Ancestors(_trigger).OfType<ScrollViewer>());

    private void Open()
    {
        if (_opening is not null) return;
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

            // A queued timeout from a previous click cannot dismiss a new bubble.
            _deadline = Clock.CreateTimer(_ => _trigger.Dispatcher.InvokeAsync(() =>
            {
                if (_opening == opening) Close();
            }), null, TimeSpan.FromSeconds(6), Timeout.InfiniteTimeSpan);
        }
        catch
        {
            try { Close(); } catch { }
            throw;
        }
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
        _deadline?.Dispose();
        _deadline = null;
        _trigger.IsChecked = false;
        _popup.IsOpen = false;
    }

    private void ObserveInput(object sender, PreProcessInputEventArgs args)
    {
        if (args.StagingItem.Input is KeyEventArgs { Key: Key.Escape } key
            && (key.RoutedEvent == Keyboard.PreviewKeyDownEvent || key.RoutedEvent == Keyboard.KeyDownEvent))
        {
            Close();
            key.Handled = true;
        }
        else if (args.StagingItem.Input is MouseButtonEventArgs mouse
            && (mouse.RoutedEvent == Mouse.PreviewMouseDownEvent || mouse.RoutedEvent == Mouse.MouseDownEvent)
            && (mouse.OriginalSource ?? Mouse.DirectlyOver) is DependencyObject source
            && !SettingsOverlayOwnership.IsWithin(source, _trigger)) Close();
    }

    private CustomPopupPlacement[] Place(Size size, Size target, Point offset)
    {
        if (_opening is null || PresentationSource.FromVisual(_trigger) is null) return [];
        var placements = PopupViewport.PlaceWithinBounds(_trigger, size, target, false, Bounds());
        if (placements.Length == 0) return placements;
        var point = placements[0].Point;
        var dpi = PopupViewport.ScreenScale(_trigger);
        var width = size.Width / dpi.DpiScaleX;
        var center = Math.Clamp((target.Width / 2 - point.X) / dpi.DpiScaleX, 19, Math.Max(19, width - 19));
        var above = point.Y < 0;
        _view.SearchCountPointer.RenderTransform = new MatrixTransform(1, 0, 0, above ? -1 : 1,
            center - 6, above ? size.Height / dpi.DpiScaleY - 1 : 1);
        return placements;
    }
}
