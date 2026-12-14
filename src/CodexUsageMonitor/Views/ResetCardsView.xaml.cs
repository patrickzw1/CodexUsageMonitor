namespace CodexUsageMonitor.Views;

public partial class ResetCardsView : System.Windows.Controls.UserControl
{
    public ResetCardsView()
    {
        InitializeComponent();
        OfficialDaysDisclosure.Expanded += ShowExpandedCard;
        ResetHistoryDisclosure.Expanded += ShowExpandedCard;
    }

    private void ShowExpandedCard(object sender, System.Windows.RoutedEventArgs e)
    {
        var card = (System.Windows.Controls.Expander)sender;
        Dispatcher.InvokeAsync(() =>
        {
            if (card.IsExpanded && card.IsVisible) card.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal bool HasOpenInputPopup => IsVisible && ResetHistoryMonthPicker.IsDropDownOpen;
}
