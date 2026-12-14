using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CodexUsageMonitor.ViewModels;
using System.Windows.Controls;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace CodexUsageMonitor.Controls;

public sealed class QuotaRing : Grid
{
    public static readonly DependencyProperty RemainingProperty = DependencyProperty.Register(
        nameof(Remaining), typeof(int), typeof(QuotaRing), new PropertyMetadata(-1, RemainingChanged));
    public int Remaining { get => (int)GetValue(RemainingProperty); set => SetValue(RemainingProperty, value); }
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(QuotaRing), new FrameworkPropertyMetadata(-1d,
            FrameworkPropertyMetadataOptions.AffectsRender, (d, e) =>
            {
                var remaining = Math.Round((double)e.NewValue);
                d.SetValue(LabelPropertyKey, remaining < 0 ? "—" : $"{remaining:0}%");
                d.SetValue(UsedPropertyKey, remaining < 0 ? "—" : $"{100 - remaining:0}%");
            }));
    private static readonly DependencyPropertyKey LabelPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Label), typeof(string), typeof(QuotaRing), new PropertyMetadata("—"));
    public static readonly DependencyProperty LabelProperty = LabelPropertyKey.DependencyProperty;
    public string Label => (string)GetValue(LabelProperty);
    private static readonly DependencyPropertyKey UsedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Used), typeof(string), typeof(QuotaRing), new PropertyMetadata("—"));
    public static readonly DependencyProperty UsedProperty = UsedPropertyKey.DependencyProperty;
    public string Used => (string)GetValue(UsedProperty);

    private static void RemainingChanged(DependencyObject d, DependencyPropertyChangedEventArgs args)
    {
        var ring = (QuotaRing)d;
        var previous = (double)ring.GetValue(ProgressProperty);
        var target = (double)(int)args.NewValue;
        ring.BeginAnimation(ProgressProperty, null);
        ring.SetValue(ProgressProperty, target);
        if (previous < 0 || target < 0 || !ring.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        ring.BeginAnimation(ProgressProperty, new DoubleAnimation(previous, target, TimeSpan.FromMilliseconds(360))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    public static ForecastTone ToneFor(int remaining) => remaining switch
    {
        < 0 => ForecastTone.Neutral, < 20 => ForecastTone.Critical, < 50 => ForecastTone.Warning, _ => ForecastTone.Safe
    };

    internal static Brush Signal(FrameworkElement owner, ForecastTone tone) =>
        (Brush)owner.FindResource(tone == ForecastTone.Neutral ? "MutedBrush" : $"Quota{tone}Brush");

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var progress = (double)GetValue(ProgressProperty);
        var fraction = Math.Clamp(progress / 100, 0, 1);
        var brush = Signal(this, ToneFor((int)Math.Round(progress)));
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Math.Min(center.X, center.Y) - 10;
        if (r < 20) return;
        Point At(double f, double radius) => new(center.X + radius * Math.Sin(f * Math.Tau), center.Y - radius * Math.Cos(f * Math.Tau));
        dc.DrawEllipse(null, new Pen((Brush)FindResource("QuotaTrackBrush"), 11), center, r, r);
        if (fraction == 1)
            dc.DrawEllipse(null, new Pen(brush, 11), center, r, r);
        else if (fraction > 0)
        {
            var arc = new StreamGeometry();
            var end = At(fraction, r);
            using (var path = arc.Open())
            {
                path.BeginFigure(At(0, r), false, false);
                path.ArcTo(end, new System.Windows.Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(brush, 11), arc);
            var pulse = Math.Min(1, Math.Abs(progress - Remaining) / 10);
            dc.PushOpacity(.2 + pulse * .12);
            dc.DrawEllipse(brush, null, end, 13 + pulse * 3, 13 + pulse * 3);
            dc.Pop();
            dc.DrawEllipse(null, new Pen(brush, 1), end, 9, 9);
            dc.DrawEllipse(Brushes.White, new Pen(brush, 1.5), end, 4.7, 4.7);
        }
        var muted = (Brush)FindResource("DisabledTextBrush");
        for (var i = 0; i < 12; i++)
        {
            var major = i % 3 == 0;
            var f = i / 12d;
            dc.DrawLine(new Pen(f < fraction ? brush : muted, major ? 1.9 : 1.3),
                At(f, r - 16), At(f, r - (major ? 24 : 22)));
        }
    }
}
