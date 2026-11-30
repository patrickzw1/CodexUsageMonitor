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
        Ledger.SizeChanged += Ledger_SizeChanged;
    }

    internal bool HasOpenInputPopup => IsVisible &&
        (DateFilter.IsDropDownOpen || SessionFilter.IsDropDownOpen || ModelFilter.IsDropDownOpen || DayPicker.IsDropDownOpen);

    private void Ledger_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LedgerBodyWidth = Math.Max(0, Math.Floor(e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 8));
        IsCompact = LedgerBodyWidth < 740;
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
