using System.Windows;
using System.Windows.Media;
using CodexUsageMonitor.ViewModels;
using Brush = System.Windows.Media.Brush;
using Panel = System.Windows.Controls.Panel;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace CodexUsageMonitor.Controls;

/// <summary>The marker is proportional. Only its text is constrained between the outer labels.</summary>
public sealed class QuotaTimeline : Panel
{
    public static readonly DependencyProperty ForecastProperty = DependencyProperty.Register(
        nameof(Forecast), typeof(OverviewForecast), typeof(QuotaTimeline), new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));
    public OverviewForecast? Forecast { get => (OverviewForecast?)GetValue(ForecastProperty); set => SetValue(ForecastProperty, value); }

    private double LabelWidth(double width) => Math.Min(width / 3, 102);
    protected override Size MeasureOverride(Size available)
    {
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(LabelWidth(available.Width), double.PositiveInfinity));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(double.IsFinite(available.Width) ? available.Width : 306, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var label = LabelWidth(final.Width);
        var target = (final.Width - label) * (Forecast?.Fraction ?? 1);
        var middle = Math.Max(label, Math.Min(target, final.Width - 2 * label));
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i switch { 0 => 0, 1 => middle, _ => final.Width - label }, 0, label, final.Height));
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Forecast is not { } forecast) return;
        var x = LabelWidth(ActualWidth) / 2;
        var start = new Point(x, 37);
        var reset = new Point(ActualWidth - x, 37);
        var end = new Point(x + (reset.X - x) * forecast.Fraction, 37);
        var signal = QuotaRing.Signal(this, forecast.Tone);
        var surface = (Brush)FindResource("SurfaceBrush");
        dc.DrawLine(new Pen((Brush)FindResource("MutedBrush"), 1.4) { DashStyle = DashStyles.Dash }, start, reset);
        if (forecast.Tone != ForecastTone.Neutral) dc.DrawLine(new Pen(signal, 2.5), start, end);
        dc.DrawEllipse((Brush)FindResource("InkBrush"), null, start, 6, 6);
        dc.DrawEllipse(surface, new Pen((Brush)FindResource("AccentBrush"), 2.5), reset, 6, 6);
        if (!forecast.HasEnd) return;
        dc.PushOpacity(.16);
        dc.DrawEllipse(signal, null, end, 12, 12);
        dc.Pop();
        dc.DrawEllipse(surface, new Pen(signal, 2.5), end, 6, 6);
    }
}
