using System.Windows;
using System.Windows.Media;
using CodexUsageMonitor.ViewModels;
using Brush = System.Windows.Media.Brush;
using Panel = System.Windows.Controls.Panel;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace CodexUsageMonitor.Controls;

/// <summary>Positions use a fixed quota window. Only labels move to avoid overlap.</summary>
public sealed class QuotaTimeline : Panel
{
    public static readonly DependencyProperty ForecastProperty = DependencyProperty.Register(
        nameof(Forecast), typeof(OverviewForecast), typeof(QuotaTimeline), new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));
    public OverviewForecast? Forecast { get => (OverviewForecast?)GetValue(ForecastProperty); set => SetValue(ForecastProperty, value); }

    private static double LabelWidth(double width) => Math.Min(width / 3, 102);
    private const double Origin = 9;
    private double Position(double width, double fraction) =>
        Origin + Math.Max(0, width - LabelWidth(width) / 2 - Origin) * fraction;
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
        var middle = Math.Clamp(Position(final.Width, Forecast?.EndFraction ?? 1) - label / 2,
            label, Math.Max(label, final.Width - 2 * label));
        var limit = Forecast?.HasEnd == true ? middle - label : final.Width - 2 * label;
        var now = Math.Clamp(Position(final.Width, Forecast?.ElapsedFraction ?? 0) - label / 2, 0, Math.Max(0, limit));
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i switch { 0 => now, 1 => middle, _ => final.Width - label }, 0, label, final.Height));
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Forecast is not { } forecast) return;
        var start = new Point(Origin, 37);
        var now = new Point(Position(ActualWidth, forecast.ElapsedFraction), 37);
        var reset = new Point(Position(ActualWidth, 1), 37);
        var end = new Point(Position(ActualWidth, forecast.EndFraction), 37);
        var waiting = QuotaRing.Signal(this, ForecastTone.Critical);
        var muted = (Brush)FindResource("MutedBrush");
        var surface = (Brush)FindResource("SurfaceBrush");
        dc.DrawLine(new Pen(muted, 1.5), start, now);
        dc.DrawEllipse(muted, null, start, 2.5, 2.5);
        if (forecast.Tone == ForecastTone.Neutral)
            dc.DrawLine(new Pen(muted, 1.4) { DashStyle = DashStyles.Dash }, now, reset);
        else
        {
            dc.DrawLine(new Pen(QuotaRing.Signal(this, ForecastTone.Safe), 3), now, end);
            if (end.X < reset.X)
                dc.DrawLine(new Pen(waiting, 2.5) { DashStyle = DashStyles.Dash }, end, reset);
        }
        // Short leaders keep the text connected when two events are close together.
        void Connect(int index, Point point)
        {
            if (index >= InternalChildren.Count) return;
            var center = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot((FrameworkElement)InternalChildren[index]).Left
                + LabelWidth(ActualWidth) / 2;
            if (Math.Abs(center - point.X) < 5) return;
            dc.DrawLine(new Pen(muted, 1), new Point(center, 24), new Point(point.X, 33));
        }
        Connect(0, now);
        if (forecast.HasEnd) Connect(1, end);
        dc.DrawEllipse((Brush)FindResource("InkBrush"), null, now, 5, 5);
        dc.DrawEllipse(surface, new Pen((Brush)FindResource("AccentBrush"), 2.5), reset, 6, 6);
        if (!forecast.HasEnd) return;
        dc.PushOpacity(.16);
        dc.DrawEllipse(waiting, null, end, 12, 12);
        dc.Pop();
        dc.DrawEllipse(surface, new Pen(waiting, 2.5), end, 6, 6);
    }
}
