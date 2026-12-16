using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using iNKORE.UI.WPF.Modern.Controls;

namespace STranslate.Plugin.Tts.FishAudio.View;

internal static class SettingsCardPointerTracking
{
    // iNKORE.UI.WPF.Modern 0.10.2.1 registers two instance handlers in its
    // constructor. WPF's static descriptors then own the card and its whole view.
    // Only adapt the known implementation. A different host keeps its own behavior.
    private static readonly MethodInfo? NativeHandler =
        typeof(SettingsCard).Assembly.GetName().Version == new Version(0, 10, 2, 0)
            ? typeof(SettingsCard).GetMethod("PointerStateProperties_ValueChanged",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                [typeof(object), typeof(EventArgs)])
            : null;

    private static readonly DependencyProperty PointerHandlerProperty = DependencyProperty.RegisterAttached(
        "PointerHandler", typeof(EventHandler), typeof(SettingsCardPointerTracking));
    private static readonly DependencyProperty HoveredProperty = Observe("Hovered");
    private static readonly DependencyProperty PressedProperty = Observe("Pressed");

    internal static void UseLocalTracking(SettingsCard card)
    {
        if (RemoveNativeTracking(card) is not { } handler) return;
        // Self bindings follow the original DPs even before loading and across
        // reparenting or template replacement. The delegate belongs to this card.
        card.SetValue(PointerHandlerProperty, handler);
        card.SetBinding(HoveredProperty, FromSelf(UIElement.IsMouseOverProperty));
        card.SetBinding(PressedProperty, FromSelf(ButtonBase.IsPressedProperty));
    }

    internal static EventHandler? RemoveNativeTracking(SettingsCard card)
    {
        if (NativeHandler?.ReturnType != typeof(void)) return null;
        var handler = NativeHandler.CreateDelegate<EventHandler>(card);
        var pressed = DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(SettingsCard));
        var hovered = DependencyPropertyDescriptor.FromProperty(UIElement.IsMouseOverProperty, typeof(SettingsCard));
        pressed.RemoveValueChanged(card, handler);
        hovered.RemoveValueChanged(card, handler);
        return handler;
    }

    private static DependencyProperty Observe(string name) => DependencyProperty.RegisterAttached(
        name, typeof(bool), typeof(SettingsCardPointerTracking),
        new PropertyMetadata(false, (card, _) =>
            ((EventHandler)card.GetValue(PointerHandlerProperty))(card, EventArgs.Empty)));

    private static Binding FromSelf(DependencyProperty property) => new()
    {
        RelativeSource = RelativeSource.Self,
        Mode = BindingMode.OneWay,
        Path = new PropertyPath(property),
    };
}
