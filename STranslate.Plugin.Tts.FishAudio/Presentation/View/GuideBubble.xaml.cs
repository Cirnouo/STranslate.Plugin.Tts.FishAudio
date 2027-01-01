using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class GuideBubble : UserControl
{
    private readonly ScaleTransform _flipPointer = new(1, -1);

    public GuideBubble()
    {
        InitializeComponent();
        SetExpanded(true);
    }

    internal void Reset()
    {
        SetExpanded(true);
        Instructions.ScrollToTop();
    }

    internal void Fit(double width, double height, bool above, bool confirming)
    {
        var narrow = width <= 480;
        Width = Math.Max(0, narrow ? width - 28 : 400);
        MaxHeight = confirming ? height - 12 : Math.Max(112, height - 94);
        Surface.Padding = new Thickness(narrow ? 12 : 16, height < 320 ? 7 : 12, narrow ? 12 : 16, height < 320 ? 7 : 12);
        StepTitle.FontSize = width <= 330 ? 14 : narrow ? 15 : 16;
        GuideActions.Width = narrow ? double.NaN : 210;
        GuideActions.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        Pointer.Visibility = confirming ? Visibility.Collapsed : Visibility.Visible;
        Pointer.VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        // Overlap the 7 DIP pointer with the edge by 1 DIP so its fill covers the stroke in both orientations.
        Pointer.Margin = above ? new Thickness(32, 0, 0, -6) : new Thickness(32, -6, 0, 0);
        Pointer.RenderTransform = above ? _flipPointer : Transform.Identity;
    }

    private void Fold_Click(object sender, RoutedEventArgs e) => SetExpanded(Instructions.Visibility != Visibility.Visible);

    private void SetExpanded(bool expanded)
    {
        Instructions.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Fold.Content = expanded ? "\uE70E" : "\uE70D";
        var label = expanded ? "STranslate_Plugin_Tts_FishAudio_Guide_Collapse" : "STranslate_Plugin_Tts_FishAudio_Guide_Expand";
        Fold.SetResourceReference(AutomationProperties.NameProperty, label);
        Fold.SetResourceReference(ToolTipProperty, label);
    }
}
