using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static StaTestHost;
using static TestAssertions;

internal static class SettingsCardLifetimeSuite
{
    internal static Task ReleasesViewsAsync(bool hosted) => RunOnStaThreadAsync(async () =>
    {
        var old = CreateAndRelease(hosted);
        if (!hosted)
        {
            // Without a layout pass, WPF can hold an ancestor binding target
            // until its queued DataBind and Loaded passes finish.
            await Dispatcher.Yield(DispatcherPriority.Input);
        }

        // Only this reachability test forces a collection. Keep the STA available
        // to WPF while finalizers and dispatcher-owned cleanup finish.
        await Task.Run(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        });
        AssertEqual(false, old.View.IsAlive, "An abandoned settings view must be collectible");
        AssertEqual(false, old.Card.IsAlive, "Static pointer observers must release the old model card");
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference View, WeakReference Card) CreateAndRelease(bool hosted)
    {
        using var vm = new SettingsViewModel(ContextProxy.CreateContext(), new Settings());
        var view = new SettingsView { DataContext = vm };
        var card = (SettingsCard)view.FindName("SynthesisModelCard");
        if (hosted)
        {
            using var source = new HwndSource(new HwndSourceParameters("Settings card lifetime")
            {
                Width = 640, Height = 1200, WindowStyle = unchecked((int)0x80000000),
            });
            // The application owns the theme. Its shared binding proxy can keep
            // the theme owner alive independently of any cards.
            var host = new Border();
            SettingsLayoutSuite.ApplyTheme(host);
            host.Child = view;
            source.RootVisual = host;
            SettingsLayoutSuite.Layout(host);
            AssertEqual(true, card.IsLoaded, "Exercise a mounted native card before releasing the window");
            host.Child = null;
            SettingsLayoutSuite.Layout(host);
            source.RootVisual = null;
            AssertEqual(false, card.IsLoaded, "Complete native unloading before testing reachability");
        }
        return (new WeakReference(view), new WeakReference(card));
    }

    internal static Task PointerStatesAsync() => RunOnStaThreadAsync(() =>
    {
        using var vm = new SettingsViewModel(ContextProxy.CreateContext(), new Settings());
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var card = (SettingsCard)view.FindName("SynthesisModelCard");
        using var native = new NativeSettingsCard();
        var peer = native.Card;
        var panel = new StackPanel { Resources = view.Resources };
        panel.Children.Add(view);
        panel.Children.Add(peer);
        using var source = new HwndSource(new HwndSourceParameters("Settings pointer states")
        {
            Width = 640, Height = 1200, WindowStyle = unchecked((int)0x80000000),
        });
        source.RootVisual = panel;
        SettingsLayoutSuite.Layout(panel);
        CheckStates(false);
        CheckStates(true);
        var template = card.Template;
        card.Template = null;
        SettingsLayoutSuite.Layout(panel);
        card.Template = template;
        SettingsLayoutSuite.Layout(panel);
        CheckStates(true);
        source.RootVisual = null;
        SettingsLayoutSuite.Layout(panel);
        AssertEqual(false, card.IsLoaded, "The original card must unload before remounting");
        source.RootVisual = panel;
        SettingsLayoutSuite.Layout(panel);
        AssertEqual(true, card.IsLoaded, "Remount the same card");
        CheckStates(true);

        void CheckStates(bool clickable)
        {
            card.IsClickEnabled = peer.IsClickEnabled = clickable;
            foreach (var (over, pressed) in new[] { (true, false), (true, true), (true, false), (false, false) })
            {
                foreach (var target in new[] { peer, card })
                {
                    AvatarPreviewSuite.SetHover(target, over);
                    SettingsInputInteractionSuite.SetNativeState(target, "IsPressedPropertyKey", pressed, typeof(ButtonBase));
                }
                var expected = !clickable ? "Normal" : pressed ? "Pressed" : over ? "PointerOver" : "Normal";
                AssertEqual(expected, State(peer), "The independent native card must follow pointer input");
                AssertEqual(State(peer), State(card), "The compiled card must follow native pointer states");
            }
        }

        static string? State(SettingsCard target)
        {
            var border = (FrameworkElement)target.Template.FindName("PART_RootBorder", target);
            return VisualStateManager.GetVisualStateGroups(border).OfType<VisualStateGroup>()
                .Single(group => group.Name == "CommonStates").CurrentState?.Name;
        }
    });
}
