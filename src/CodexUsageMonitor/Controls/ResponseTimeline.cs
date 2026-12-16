using System.Windows;
using System.Windows.Media;
using Panel = System.Windows.Controls.Panel;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Pen = System.Windows.Media.Pen;

namespace CodexUsageMonitor.Controls;

/// <summary>Keep the first-token dot proportional while reserving space for both endpoint labels.</summary>
public sealed class ResponseTimeline : Panel
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(ResponseTimeline), new FrameworkPropertyMetadata(0d,
            FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    private double _labelCenter;
    private double Marker(double width) => 3 + Math.Max(0, width - 6) * Math.Clamp(Fraction, 0, 1);

    protected override Size MeasureOverride(Size available)
    {
        double height = 0, width = 16;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(available);
            height = Math.Max(height, child.DesiredSize.Height);
            width += child.DesiredSize.Width;
        }
        return new Size(double.IsFinite(available.Width) ? available.Width : width, height + 18);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (InternalChildren.Count != 3) return size;
        var left = InternalChildren[0].DesiredSize;
        var middle = InternalChildren[1].DesiredSize;
        var right = InternalChildren[2].DesiredSize;
        var x = Math.Clamp(Marker(size.Width) - middle.Width / 2, left.Width + 8,
            Math.Max(left.Width + 8, size.Width - right.Width - middle.Width - 8));
        _labelCenter = x + middle.Width / 2;
        InternalChildren[0].Arrange(new Rect(new Point(0, 0), left));
        InternalChildren[1].Arrange(new Rect(new Point(x, 0), middle));
        InternalChildren[2].Arrange(new Rect(new Point(size.Width - right.Width, 0), right));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var y = ActualHeight - 5;
        var x = Marker(ActualWidth);
        var muted = (Brush)FindResource("MutedBrush");
        var ink = (Brush)FindResource("InkBrush");
        var accent = (Brush)FindResource("IndigoBrush");
        dc.DrawLine(new Pen(muted, 2), new Point(3, y), new Point(x, y));
        dc.DrawLine(new Pen(accent, 2), new Point(x, y), new Point(ActualWidth - 3, y));
        dc.DrawLine(new Pen(muted, 1), new Point(_labelCenter, y - 11), new Point(x, y - 2));
        dc.DrawEllipse(ink, null, new Point(3, y), 3, 3);
        dc.DrawEllipse(ink, null, new Point(x, y), 3, 3);
        dc.DrawEllipse(accent, null, new Point(ActualWidth - 3, y), 3, 3);
    }
}
