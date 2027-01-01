using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace STranslate.Plugin.Tts.FishAudio.View;

// A single owner for the +N trigger, native popup and temporary input hooks.
// The host supplies the ordered pills and decides which ones fit inline.
internal sealed class PillOverflowPopup
{
    private readonly FrameworkElement _host;
    private readonly LanguageMoreButton _trigger;
    private readonly TextBlock _label;
    private readonly Popup _popup;
    private readonly MenuSurface _surface;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _count;
    private readonly Func<bool> _canOpen;
    private readonly object _ownershipToken = new();
    private readonly PopupScrollbarLane _scrollbarLane;
    internal PopupMaterial Material { get; }

    private FrameworkElement? _owner;
    private Window? _window;
    private bool _ownsPopupInput;
    private readonly List<ScrollViewer> _scrollOwners = [];

    internal PillOverflowPopup(FrameworkElement host, LanguageMoreButton trigger, Popup popup, MenuSurface surface,
        ScrollViewer scroll, TextBlock count, string headingKey, Func<bool> canOpen, IPopupBackdropApi? backdropApi = null)
    {
        _host = host;
        _trigger = trigger;
        _label = (TextBlock)trigger.Content;
        _popup = popup;
        _surface = surface;
        _scroll = scroll;
        _count = count;
        _canOpen = canOpen;
        _scrollbarLane = new PopupScrollbarLane(scroll);
        Material = new PopupMaterial(popup, surface, backdropApi, headingKey);
        trigger.Overflow = this;
        trigger.Click += Toggle;
        popup.CustomPopupPlacementCallback = PlacePopup;
        popup.Closed += (_, _) => ReleasePopupOwnership();
        host.DataContextChanged += (_, _) => ClosePopup();
        host.Unloaded += (_, _) => ClosePopup();
        host.IsVisibleChanged += (_, _) => { if (!host.IsVisible) ClosePopup(); };
    }

    internal bool IsPopupOpen => _popup.IsOpen;
    internal bool HasOwnership => _owner is not null || _ownsPopupInput;

    internal double MeasureOverflow(int remaining)
    {
        if (remaining == 0) return 0;
        _trigger.Visibility = Visibility.Visible;
        // Keep one text element in the template: changing Button.Content strings can
        // defer its ContentPresenter update until after this candidate's measure.
        _label.Text = $"+{remaining}";
        _trigger.ApplyTemplate();
        _label.InvalidateMeasure();
        if (_trigger.Template.FindName("Surface", _trigger) is Border surface)
        {
            surface.Child.InvalidateMeasure();
            surface.InvalidateMeasure();
        }
        _trigger.InvalidateMeasure();
        _trigger.Measure(new Size(double.PositiveInfinity, 20.5));
        return _trigger.DesiredSize.Width;
    }

    private void Toggle(object sender, RoutedEventArgs args)
    {
        if (IsPopupOpen) ClosePopup();
        else OpenPopup();
        args.Handled = true;
    }

    internal void OpenPopup()
    {
        if (IsPopupOpen || !_canOpen() || !_host.IsVisible || !_host.IsLoaded) return;
        _window = Window.GetWindow(_host);
        _owner = SettingsOverlayOwnership.FindOwner(_host);
        SettingsOverlayOwnership.Acquire(_owner, _ownershipToken, () => ClosePopup());
        _owner.SizeChanged += OwnerSizeChanged;
        _owner.IsVisibleChanged += OwnerVisibilityChanged;
        foreach (var viewer in SettingsOverlayOwnership.Ancestors(_host).OfType<ScrollViewer>())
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
        InputManager.Current.PreProcessInput += ObserveInput;
        _ownsPopupInput = true;
        try
        {
            if (!PreparePopupBounds()) { ReleasePopupOwnership(); return; }
            _scrollbarLane.Begin();
            Material.Begin();
            _popup.IsOpen = true;
            if (PresentationSource.FromVisual(_surface) is null || !PreparePopupBounds()) { ClosePopup(); return; }
        }
        catch
        {
            // Retirement must not replace the failure that prevented opening.
            try { ClosePopup(); } catch { }
            throw;
        }
        _trigger.IsExpanded = true;
    }

    internal void ClosePopup(bool returnFocus = false)
    {
        if (!_popup.IsOpen && !_ownsPopupInput) return;
        _popup.IsOpen = false;
        ReleasePopupOwnership();
        if (returnFocus && _trigger.IsVisible && _trigger.IsLoaded) _trigger.Focus();
    }

    private void ReleasePopupOwnership()
    {
        if (!_ownsPopupInput) return;
        _ownsPopupInput = false;
        _scrollbarLane.End();
        _trigger.IsExpanded = false;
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
        }
        if (_owner is not null)
        {
            _owner.SizeChanged -= OwnerSizeChanged;
            _owner.IsVisibleChanged -= OwnerVisibilityChanged;
            SettingsOverlayOwnership.Release(_owner, _ownershipToken);
        }
        _window = null;
        _owner = null;
        // Retire all input/overlay subscriptions even if native cleanup fails.
        Material.End();
    }

    private void ObserveInput(object sender, PreProcessInputEventArgs args)
    {
        // StaysOpen=true deliberately avoids Popup's mouse capture dismissal on the
        // trigger's mouse-down followed by an accidental reopen on Button.Click.
        if (args.StagingItem.Input is KeyEventArgs { Key: Key.Escape } key
            && (key.RoutedEvent == Keyboard.PreviewKeyDownEvent || key.RoutedEvent == Keyboard.KeyDownEvent))
        {
            ClosePopup(true);
            key.Handled = true;
        }
        else if (args.StagingItem.Input is MouseButtonEventArgs mouse
                 && (mouse.RoutedEvent == Mouse.PreviewMouseDownEvent || mouse.RoutedEvent == Mouse.MouseDownEvent)
                 && (mouse.OriginalSource ?? Mouse.DirectlyOver) is DependencyObject source
                 && !SettingsOverlayOwnership.IsWithin(source, _trigger) && !SettingsOverlayOwnership.IsWithin(source, _surface)) ClosePopup();
    }

    private void OwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) { if (_owner?.IsVisible != true) ClosePopup(); }
    private void WindowDeactivated(object? sender, EventArgs args) => ClosePopup();
    private void WindowLocationChanged(object? sender, EventArgs args) => Reposition();
    private void OwnerSizeChanged(object sender, SizeChangedEventArgs args) => Reposition();
    private void OwnerScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (args.OriginalSource is ScrollViewer viewer && _scrollOwners.Contains(viewer)
            && (args.VerticalChange != 0 || args.HorizontalChange != 0)) ClosePopup();
    }
    private bool PreparePopupBounds() => PopupViewport.Prepare(_trigger, _owner, _scrollOwners,
        _surface, _scroll, [_count], _surface.MaxWidth, 280);
    internal void Reposition()
    {
        if (!IsPopupOpen || _owner is null) return;
        if (!PreparePopupBounds()) { ClosePopup(); return; }
        // Changing the offset asks WPF to re-run native custom placement.
        _popup.HorizontalOffset = _popup.HorizontalOffset == 0 ? .01 : 0;
    }

    private CustomPopupPlacement[] PlacePopup(Size popupSize, Size targetSize, Point offset) =>
        PopupViewport.Place(_trigger, _surface, _owner, _scrollOwners, popupSize, targetSize, alignRight: false);
}
