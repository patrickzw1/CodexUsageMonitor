using System.Windows.Controls;

namespace CodexUsageMonitor.Views;

public partial class HistoryView : System.Windows.Controls.UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        foreach (var choice in Periods.Children.OfType<System.Windows.Controls.RadioButton>()) choice.Click += Range_Click;
        ModelDetails.Click += Details_Click;
        HistoryDailyTrend.DateInvoked += day =>
        {
            if (DataContext is ViewModels.MainViewModel vm) vm.OpenRequestsFor(day, day);
        };
    }

    private void Range_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton { Tag: string range } && DataContext is ViewModels.MainViewModel vm)
            vm.HistoryRangeKey = range;
    }

    private void Details_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel vm) return;
        vm.AnalysisDetailsVisible = !vm.AnalysisDetailsVisible;
        AnalysisScroller.ScrollToTop();
    }

    internal bool HasOpenInputPopup => IsVisible &&
        (HistoryRangePicker.IsDropDownOpen || HistoryYearPicker.IsDropDownOpen || HistoryMonthPicker.IsDropDownOpen ||
         HistoryStartDatePicker.IsDropDownOpen || HistoryEndDatePicker.IsDropDownOpen);
}
