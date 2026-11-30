using System.Windows;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;

namespace CodexUsageMonitor.Controls;

/// <summary>Place two sections side by side when both fit, or stack them in reading order.</summary>
public sealed class ResponsiveColumns : Panel
{
    public double Breakpoint { get; set; } = 700;
    public double FirstShare { get; set; } = 0.64;
    public double Gap { get; set; } = 12;

    protected override Size MeasureOverride(Size available)
    {
        var sideBySide = double.IsFinite(available.Width) && available.Width >= Breakpoint;
        var contentWidth = Math.Max(0, available.Width - Gap);
        var width = 0d;
        var height = 0d;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(sideBySide ? contentWidth * (i == 0 ? FirstShare : 1 - FirstShare) : available.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height = sideBySide ? Math.Max(height, child.DesiredSize.Height) : height + child.DesiredSize.Height + (i == 0 ? 0 : Gap);
        }
        return new Size(double.IsFinite(available.Width) ? available.Width : width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var sideBySide = final.Width >= Breakpoint;
        var left = Math.Max(0, final.Width - Gap) * FirstShare;
        var top = 0d;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var bounds = sideBySide
                ? new Rect(i == 0 ? 0 : left + Gap, 0, i == 0 ? left : Math.Max(0, final.Width - left - Gap), final.Height)
                : new Rect(0, top, final.Width, child.DesiredSize.Height);
            child.Arrange(bounds);
            top += child.DesiredSize.Height + Gap;
        }
        return final;
    }
}
