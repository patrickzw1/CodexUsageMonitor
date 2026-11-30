namespace CodexUsageMonitor.Views;

public partial class ResetCardsView : System.Windows.Controls.UserControl
{
    public ResetCardsView() => InitializeComponent();

    internal bool HasOpenInputPopup => IsVisible && ResetHistoryMonthPicker.IsDropDownOpen;
}
