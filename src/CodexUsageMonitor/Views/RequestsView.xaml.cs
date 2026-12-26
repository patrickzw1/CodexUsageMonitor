using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CodexUsageMonitor.ViewModels;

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
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old)
            {
                old.RequestResultsReplacing -= KeepReadingPosition;
                old.RequestFilterApplied -= ShowFirstPage;
                old.SessionSortChanged -= ShowFirstSession;
            }
            if (e.NewValue is MainViewModel current)
            {
                current.RequestResultsReplacing += KeepReadingPosition;
                current.RequestFilterApplied += ShowFirstPage;
                current.SessionSortChanged += ShowFirstSession;
            }
        };
    }

    private void ShowFirstPage()
    {
        // Both modes share the filter. A hidden viewer applies its queued offset when it next lays out.
        FindChild<ScrollViewer>(Ledger)?.ScrollToTop();
        FindChild<ScrollViewer>(ConversationTree)?.ScrollToTop();
    }

    private void ShowFirstSession()
    {
        if (DataContext is not MainViewModel { Conversations.Count: > 0 } vm) return;
        var order = vm.Conversations;
        Dispatcher.InvokeAsync(() =>
        {
            if (!ConversationTree.IsVisible || !ReferenceEquals(ConversationTree.ItemsSource, order)) return;
            // A newly leading session can be taller than the viewport. Measure it before aligning its top.
            ConversationTree.ScrollIntoView(order[0]);
            ConversationTree.UpdateLayout();
            FindChild<ScrollViewer>(ConversationTree)?.ScrollToTop();
        }, DispatcherPriority.Loaded);
    }

    private void KeepReadingPosition(CancellationToken token, Task details)
    {
        ItemsControl list = ConversationTree.IsVisible ? ConversationTree : Ledger;
        if (!list.IsVisible || FindChild<ScrollViewer>(list) is not { } scroll) return;
        var offset = scroll.VerticalOffset;
        var viewport = (UIElement?)FindChild<ScrollContentPresenter>(scroll) ?? list;
        var anchor = list == ConversationTree ? FindChild<VirtualizingStackPanel>(list)?.Children
            .OfType<ListBoxItem>().FirstOrDefault(item => item.TranslatePoint(default, viewport).Y + item.ActualHeight > 0) : null;
        var code = (anchor?.DataContext as RequestSessionViewModel)?.Code;
        var top = anchor?.TranslatePoint(default, viewport).Y ?? 0;
        var refreshedOrder = (DataContext as MainViewModel)?.Conversations;
        bool IsCurrent() => list.IsVisible && (list != ConversationTree || ReferenceEquals(list.ItemsSource, refreshedOrder));

        // Replacing ItemsSource can change both the scroll offset and the ordering of sessions.
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent()) return;
            if (code is null || ConversationTree.Items.OfType<RequestSessionViewModel>().FirstOrDefault(c => c.Code == code) is not { } session)
            {
                scroll.ScrollToVerticalOffset(offset);
                return;
            }
            // The virtualizing panel estimates unmeasured rows from the expanded row's height.
            if (offset > 0)
            {
                scroll.ScrollToTop();
                ConversationTree.UpdateLayout();
            }
            ConversationTree.ScrollIntoView(session);
            ConversationTree.UpdateLayout();
            Align(session);
            ConversationTree.UpdateLayout();
            if (!details.IsCompleted) _ = FinishAsync(session);
        }, DispatcherPriority.Loaded, token);

        void Align(RequestSessionViewModel session)
        {
            if (list.ItemContainerGenerator.ContainerFromItem(session) is ListBoxItem item)
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + item.TranslatePoint(default, viewport).Y - top);
        }

        // A pending turn may be too short to reach the original position. Correct it once, unless the reader moved.
        async Task FinishAsync(RequestSessionViewModel session)
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            var moved = false;
            void OnScroll(object sender, ScrollChangedEventArgs e)
            {
                if (e.OriginalSource == scroll && e.VerticalChange != 0 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
                    moved = true;
            }
            scroll.ScrollChanged += OnScroll;
            try { await details.WaitAsync(token); }
            catch (OperationCanceledException) { return; }
            finally { scroll.ScrollChanged -= OnScroll; }
            if (moved || token.IsCancellationRequested) return;
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (IsCurrent() && session.Expanded) Align(session);
            }, DispatcherPriority.Loaded, token);
        }
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match) return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindChild<T>(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }

    internal bool HasOpenInputPopup => IsVisible &&
        (DateFilter.IsDropDownOpen || SessionFilter.IsDropDownOpen || ModelFilter.IsDropDownOpen ||
         SessionSort.IsDropDownOpen || DayPicker.IsDropDownOpen);

    public static readonly DependencyProperty SummaryColumnsProperty =
        DependencyProperty.Register(nameof(SummaryColumns), typeof(int), typeof(RequestsView), new PropertyMetadata(4));
    public int SummaryColumns { get => (int)GetValue(SummaryColumnsProperty); private set => SetValue(SummaryColumnsProperty, value); }

    private void Names_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.MainViewModel model) return;
        model.ToggleRequestNames();
        if (!model.IsNameConfirmationPending) return;
        CancelNamesButton.Focus();
        RequestHeader.UpdateLayout();
        NameConfirmation.BringIntoView(new Rect(0, 0, NameConfirmation.ActualWidth,
            Math.Min(NameConfirmation.ActualHeight, RequestHeader.ViewportHeight)));
    }

    private void CancelNames_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel model) model.DismissRequestNames();
        ShowNamesButton.Focus();
        ShowNamesButton.BringIntoView();
        MetricHint.Dismiss(Dispatcher);
    }

    private void ConfirmNames_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel model) model.ConfirmRequestNames();
        ShowNamesButton.Focus();
        // Show the lookup status once at consent. A late result must not steal the reader's position.
        RequestHeader.UpdateLayout();
        RequestHeader.ScrollToBottom();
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
        // Reserve room for a scrollable list and its paging controls even when filters wrap.
        RequestHeader.MaxHeight = Math.Max(0, e.NewSize.Height - 184);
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
