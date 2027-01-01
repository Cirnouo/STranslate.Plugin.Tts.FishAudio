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
    private readonly ToggleButton _trigger;
    private readonly Popup _popup;
    private readonly MenuSurface _surface;
    private readonly UIElement _pointer;
    private readonly Hyperlink? _link;
    private Window? _window;
    private Point _anchor;
    private ITimer? _deadline;
    private object? _opening;

    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    internal InfoPopover(SettingsView view, ToggleButton trigger, Popup popup, MenuSurface surface, UIElement pointer, Hyperlink? link = null)
    {
        _view = view;
        _trigger = trigger;
        _popup = popup;
        _surface = surface;
        _pointer = pointer;
        _link = link;
        if (link is not null)
        {
            popup.Child.MouseEnter += (_, _) => Pause();
            popup.Child.MouseLeave += (_, _) => Resume();
            popup.Child.IsKeyboardFocusWithinChanged += (_, _) => Resume();
            trigger.PreviewKeyDown += (_, args) =>
            {
                if (popup.IsOpen && args.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
                    args.Handled = link.Focus();
            };
            link.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Tab) args.Handled = trigger.Focus();
            };
        }
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Closed += (_, _) => Close();
        _trigger.Checked += (_, _) => Open();
        _trigger.Unchecked += (_, _) => Close();
        _trigger.IsVisibleChanged += (_, _) => { if (!_trigger.IsVisible) Close(); };
        _trigger.Unloaded += (_, _) => Close();
        _trigger.DataContextChanged += (_, _) => Close();
    }

    private const double MaximumWidth = 336;

    private Rect Bounds()
    {
        var bounds = PopupViewport.VisibleBounds(_trigger, _view,
            SettingsOverlayOwnership.Ancestors(_trigger).OfType<ScrollViewer>());
        if (_popup != _view.PermissionPopup || bounds.IsEmpty) return bounds;

        // The transparent shadow margin can share the viewport gutter. Keep the
        // visible surface inset and leave the vertical anchor clearance intact.
        var scale = PopupViewport.ScreenScale(_trigger).DpiScaleX;
        var extra = Math.Min(_view.PermissionHelp.Margin.Left * scale, (MaximumWidth * scale - bounds.Width) / 2);
        if (extra > 0) bounds.Inflate(extra, 0);
        return bounds;
    }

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
            _popup.MaxWidth = Math.Min(MaximumWidth, bounds.Width / PopupViewport.ScreenScale(_trigger).DpiScaleX);
            if (_popup == _view.PermissionPopup) _view.FitPermissionHelp(compact: _popup.MaxWidth < MaximumWidth - .01);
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
        // The transparent top/bottom margins already contain the pointer and its clearance.
        var placements = PopupViewport.PlaceWithinBounds(_trigger, size, target, false, Bounds(), anchorGap: 0);
        if (placements.Length == 0)
        {
            _surface.AlignPointer(null, Rect.Empty);
            return placements;
        }
        var point = placements[0].Point;
        var dpi = PopupViewport.ScreenScale(_trigger);
        // Transform the trigger into popup DIPs. Clamp to the visible corners,
        // excluding the transparent gutter used for the shadow and pointer.
        var trigger = new Rect(-point.X / dpi.DpiScaleX, -point.Y / dpi.DpiScaleY,
            target.Width / dpi.DpiScaleX, target.Height / dpi.DpiScaleY);
        var gutter = _surface.Margin;
        var menu = new Rect(gutter.Left, gutter.Top,
            Math.Max(0, size.Width / dpi.DpiScaleX - gutter.Left - gutter.Right),
            Math.Max(0, size.Height / dpi.DpiScaleY - gutter.Top - gutter.Bottom));
        var transform = PopupViewport.MenuPointerTransform(trigger, menu);
        if (transform is { } matrix) _pointer.RenderTransform = new MatrixTransform(matrix);
        _pointer.Visibility = transform.HasValue ? Visibility.Visible : Visibility.Hidden;
        _surface.AlignPointer(transform, menu);
        return placements;
    }
}
