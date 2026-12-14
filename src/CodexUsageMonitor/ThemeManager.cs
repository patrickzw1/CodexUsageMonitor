using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WpfApplication = System.Windows.Application;

namespace CodexUsageMonitor;

internal static class ThemeManager
{
    private static readonly (string Key, string Light, string Dark)[] Palette =
    [
        ("InkBrush", "#151823", "#FFF3F2F6"),
        ("MutedBrush", "#515A6C", "#FFBFBDC8"),
        ("IndigoBrush", "#315FC7", "#FFB6BCFF"),
        ("BlueBrush", "#3978E7", "#FFB6BCFF"),
        ("VioletBrush", "#7C63E7", "#AA98FF"),
        ("AmberBrush", "#C98016", "#F1B963"),
        ("GreenBrush", "#14755B", "#54CAA5"),
        ("QuotaSafeBrush", "#14755B", "#54DAAC"),
        ("QuotaWarningBrush", "#87520A", "#FFD155"),
        ("QuotaCriticalBrush", "#B42318", "#FF7178"),
        ("QuotaTrackBrush", "#DCE2EC", "#2B2B32"),
        ("LineBrush", "#FFDCE2EC", "#FF36353D"),
        ("SurfaceBrush", "#FFF2F4F8", "#FF08080B"),
        ("CardBrush", "#FFFFFFFF", "#FF0C0C0F"),
        ("FlyoutSurfaceBrush", "#FFF9FBFE", "#FF1B1B22"),
        ("FlyoutBorderBrush", "#FFCBD3E1", "#FF51505F"),
        ("SubtleBrush", "#160F172A", "#28FFFFFF"),
        ("FrameBorderBrush", "#FFC9D2E0", "#FF34343C"),
        ("CardBorderBrush", "#FFD9DFE9", "#FF3D3C43"),
        ("CardHoverBrush", "#FFF9FBFF", "#FF1A1920"),
        ("CardHoverBorderBrush", "#FFC2CCDB", "#FF605F70"),
        ("ChromeBrush", "#FFF8FAFD", "#FF101015"),
        ("TabHostBrush", "#FFE7ECF3", "#FF101015"),
        ("SelectionBrush", "#FFDCE7FF", "#FF292830"),
        ("SelectionHoverBrush", "#FFD1DFFF", "#FF34333C"),
        ("RangeHostBrush", "#FFE7ECF3", "#FF141419"),
        ("InsetBrush", "#FFF3F6FA", "#FF141419"),
        ("InnerCardBrush", "#FFF6F8FB", "#FF131317"),
        ("InnerCardBorderBrush", "#FFE1E6EF", "#FF333239"),
        ("HoverBrush", "#140F172A", "#20FFFFFF"),
        ("PressedBrush", "#220F172A", "#32FFFFFF"),
        ("DisabledTextBrush", "#7C8492", "#8590A2"),
        ("AccentBrush", "#315FC7", "#FFB7B9FF"),
        ("AccentHoverBrush", "#2853B0", "#FFCDD0FF"),
        ("AccentPressedBrush", "#214795", "#FF9A9EE8"),
        ("AccentSubtleBrush", "#26315FC7", "#3885A8FF"),
        ("AccentFaintBrush", "#14315FC7", "#2085A8FF"),
        ("OnAccentBrush", "#FFFFFFFF", "#FF191828"),
        ("AccentFocusBrush", "#3978E7", "#FFC5C6FF"),
        ("ButtonSecondaryBrush", "#D9DEE7", "#FF282830"),
        ("ButtonSecondaryHoverBrush", "#C9D0DB", "#FF34343F"),
        ("ButtonSecondaryPressedBrush", "#B8C2D0", "#FF41414C"),
        ("ButtonSecondaryBorderBrush", "#FF6B778A", "#FF787780"),
        ("ErrorBrush", "#B42318", "#FFFF8A80"),
        ("OnErrorBrush", "#FFFFFFFF", "#FF1A0B0A"),
        ("ButtonDangerHoverBrush", "#961E16", "#FFFFAAA3"),
        ("ButtonDangerPressedBrush", "#7A1812", "#FFF56F65"),
        ("ToggleTrackBrush", "#C8CDD6", "#5A6575"),
        ("ProgressTrackBrush", "#260F172A", "#FF46454E"),
        ("ScrollThumbBrush", "#806B7280", "#808995A8"),
        ("ScrollThumbHoverBrush", "#A65D6678", "#B0A8B3C4"),
        ("ScrollThumbActiveBrush", "#C8315FC7", "#D085A8FF"),
        ("WarningPanelBrush", "#D9FFF4DC", "#E3392D1C"),
        ("WarningBorderBrush", "#85E4AA57", "#A6785125"),
        ("WarningTextBrush", "#87520A", "#FFD18A"),
        ("IndigoSubtleBrush", "#26315FC7", "#3885A8FF"),
        ("IndigoTrackBrush", "#2A315FC7", "#FF424149"),
        ("AmberSubtleBrush", "#27E6A63B", "#3AF1B963"),
        ("AmberTrackBrush", "#35E6A63B", "#45F1B963"),
        ("VioletSubtleBrush", "#228667E8", "#3AAA98FF"),
        ("PaceConsumedBrush", "#97A0AF", "#778399"),
        ("PaceDividerBrush", "#F8FFFFFF", "#FF08080B"),
        ("PaceMarkerBrush", "#1F2937", "#E8F0FF")
    ];

    public static bool IsDarkMode { get; private set; }

    public static void Apply(bool isDarkMode)
    {
        IsDarkMode = isDarkMode;
        var resources = WpfApplication.Current.Resources;
        foreach (var (key, light, dark) in Palette)
        {
            var brush = new SolidColorBrush(Parse(isDarkMode ? dark : light));
            brush.Freeze();
            resources[key] = brush;
        }

        foreach (Window window in WpfApplication.Current.Windows)
        {
            WindowBackdrop.Apply(window, isDarkMode);
            InvalidateVisualTree(window);
        }
    }

    private static MediaColor Parse(string value)
        => (MediaColor)MediaColorConverter.ConvertFromString(value);

    private static void InvalidateVisualTree(DependencyObject root)
    {
        if (root is UIElement element)
        {
            element.InvalidateVisual();
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            InvalidateVisualTree(VisualTreeHelper.GetChild(root, index));
        }
    }
}
