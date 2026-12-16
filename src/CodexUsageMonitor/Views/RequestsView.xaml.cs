using System.Windows;
using System.Windows.Controls;

namespace CodexUsageMonitor.Views;

public partial class RequestsView : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(RequestsView));
    public bool IsCompact { get => (bool)GetValue(IsCompactProperty); private set => SetValue(IsCompactProperty, value); }

    public static readonly DependencyProperty LedgerBodyWidthProperty =
        DependencyProperty.Register(nameof(LedgerBodyWidth), typeof(double), typeof(RequestsView));
    public double LedgerBodyWidth { get => (double)GetValue(LedgerBodyWidthProperty); private set => SetValue(LedgerBodyWidthProperty, value); }

    private readonly double[] _weights;

    public RequestsView()
    {
        InitializeComponent();
        _weights = Ledger.Columns.Select(column => column.Width.Value).ToArray();
    }

    internal bool HasOpenInputPopup => IsVisible &&
        (DateFilter.IsDropDownOpen || SessionFilter.IsDropDownOpen || ModelFilter.IsDropDownOpen || DayPicker.IsDropDownOpen);

    public static readonly DependencyProperty SummaryColumnsProperty =
        DependencyProperty.Register(nameof(SummaryColumns), typeof(int), typeof(RequestsView), new PropertyMetadata(4));
    public int SummaryColumns { get => (int)GetValue(SummaryColumnsProperty); private set => SetValue(SummaryColumnsProperty, value); }

    private void Names_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel model) return;
        model.ToggleRequestNames();
        if (model.IsNameConfirmationPending) CancelNamesButton.Focus();
    }

    private void CancelNames_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel model) model.DismissRequestNames();
        ShowNamesButton.Focus();
        MetricHint.Dismiss(Dispatcher);
    }

    private void ConfirmNames_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel model) model.ConfirmRequestNames();
        ShowNamesButton.Focus();
        MetricHint.Dismiss(Dispatcher);
    }

    internal bool CollapseDetails()
    {
        if (!IsVisible) return false;
        if (DataContext is ViewModels.MainViewModel { BySession: true } vm)
        {
            var open = vm.Conversations.Where(session => session.Expanded)
                .SelectMany(session => session.Turns).FirstOrDefault(turn => turn.Expanded);
            if (open is null) return false;
            open.Expanded = false;
            return true;
        }
        if (Ledger.SelectedIndex < 0) return false;
        Ledger.UnselectAll();
        return true;
    }

    private void Ledger_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject target &&
            ItemsControl.ContainerFromElement(Ledger, target) is DataGridRow { IsSelected: true } &&
            target is System.Windows.Media.Visual visual &&
            FindCell(visual) is not null)
            e.Handled = CollapseDetails();
    }

    private static DataGridCell? FindCell(DependencyObject? element)
    {
        while (element is not null && element is not DataGridRow)
        {
            if (element is DataGridCell cell) return cell;
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    private void Ledger_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || e.OriginalSource is System.Windows.Controls.Button) return;
        if (Ledger.CurrentItem is not { } item) return;
        if (Ledger.SelectedItem == item) CollapseDetails();
        else Ledger.SelectedItem = item;
        e.Handled = true;
    }

    private void Ledger_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LedgerBodyWidth = Math.Max(0, Math.Floor(e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 8));
        IsCompact = LedgerBodyWidth < 765;
        SummaryColumns = LedgerBodyWidth < 680 ? 2 : 4;
        var visibility = IsCompact ? Visibility.Collapsed : Visibility.Visible;
        InputColumn.Visibility = OutputColumn.Visibility = CacheColumn.Visibility =
            WaitColumn.Visibility = SpeedColumn.Visibility = visibility;

        // A grouped DataGrid measures row details with unbounded horizontal space.
        // Distribute the actual viewport across visible columns and bound the details to the same width.
        var columns = Ledger.Columns.Where(column => column.Visibility == Visibility.Visible).ToArray();
        var extra = Math.Max(0, LedgerBodyWidth - columns.Sum(column => column.MinWidth));
        var weight = columns.Sum(column => _weights[column.DisplayIndex]);
        foreach (var column in columns)
            column.Width = new DataGridLength(column.MinWidth + extra * _weights[column.DisplayIndex] / weight);
    }
}
