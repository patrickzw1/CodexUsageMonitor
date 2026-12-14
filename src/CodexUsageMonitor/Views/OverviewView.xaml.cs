using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Animation;
using CodexUsageMonitor.Controls;

namespace CodexUsageMonitor.Views;

public partial class OverviewView : System.Windows.Controls.UserControl
{
    public OverviewView() => InitializeComponent();

    private int _previous = -1;
    private void ForecastUpdated(object sender, DataTransferEventArgs e)
    {
        if (e.Property != QuotaTimeline.ForecastProperty) return;
        var value = ((QuotaTimeline)sender).Forecast?.Remaining ?? -1;
        var animate = IsVisible && _previous >= 0 && value >= 0 && _previous != value && SystemParameters.ClientAreaAnimation;
        _previous = value;
        ForecastPanel.BeginAnimation(OpacityProperty, animate
            ? new DoubleAnimation(.4, 1, TimeSpan.FromMilliseconds(240)) { FillBehavior = FillBehavior.Stop }
            : null);
    }
}
