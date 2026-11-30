using System.Windows.Controls;

namespace CodexUsageMonitor.Views;

public partial class HistoryView : System.Windows.Controls.UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        HistoryDailyTrend.DateInvoked += day =>
        {
            if (DataContext is ViewModels.MainViewModel vm) vm.OpenRequestsFor(day, day);
        };
    }

    internal bool HasOpenInputPopup => IsVisible &&
        (HistoryRangePicker.IsDropDownOpen || HistoryYearPicker.IsDropDownOpen || HistoryMonthPicker.IsDropDownOpen ||
         HistoryStartDatePicker.IsDropDownOpen || HistoryEndDatePicker.IsDropDownOpen);
}
