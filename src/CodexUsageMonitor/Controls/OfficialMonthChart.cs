using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CodexUsageMonitor.ViewModels;
using Brush = System.Windows.Media.Brush;
using Control = System.Windows.Controls.Control;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;

namespace CodexUsageMonitor.Controls;

/// <summary>Calendar slots from the first through today. A missing bucket is never plotted as zero.</summary>
public sealed class OfficialMonthChart : Control
{
    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(IReadOnlyList<OverviewDay>), typeof(OfficialMonthChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((OfficialMonthChart)d).ClearSelection()));
    public IReadOnlyList<OverviewDay>? Days { get => (IReadOnlyList<OverviewDay>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    private static readonly DependencyPropertyKey DetailPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Detail), typeof(string), typeof(OfficialMonthChart), new PropertyMetadata(null));
    public static readonly DependencyProperty DetailProperty = DetailPropertyKey.DependencyProperty;
    public string? Detail => (string?)GetValue(DetailProperty);
    private int _selected = -1;
    private int _pinned = -1;

    public OfficialMonthChart()
    {
        IsVisibleChanged += (_, _) => { if (!IsVisible) ClearSelection(); };
    }

    private void ClearSelection()
    {
        _pinned = -1;
        SelectDay(-1);
    }

    private void ToggleDay(int index)
    {
        _pinned = _pinned == index ? -1 : index;
        SelectDay(_pinned);
    }

    private void SelectDay(int index)
    {
        if (index == _selected) return;
        _selected = index;
        SetValue(DetailPropertyKey, index < 0 ? null : Days![index].Detail);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Days is { Count: > 0 } days && ActualWidth > 0)
            SelectDay(Math.Clamp((int)(e.GetPosition(this).X / ActualWidth * days.Count), 0, days.Count - 1));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Days is not { Count: > 0 } days || ActualWidth <= 0) return;
        Focus();
        ToggleDay(Math.Clamp((int)(e.GetPosition(this).X / ActualWidth * days.Count), 0, days.Count - 1));
        e.Handled = true;
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); SelectDay(_pinned); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); ClearSelection(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (Days is { Count: > 0 } days && _selected < 0) SelectDay(days.Count - 1);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Days is not { Count: > 0 } days) return;
        var last = days.Count - 1;
        if (e.Key is Key.Space or Key.Enter)
        {
            ToggleDay(_selected < 0 ? last : _selected);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _selected >= 0)
        {
            ClearSelection();
            e.Handled = true;
            return;
        }
        var index = e.Key switch
        {
            Key.Home => 0, Key.End => last,
            Key.Left => _selected < 0 ? last : Math.Max(0, _selected - 1),
            Key.Right => Math.Min(last, _selected + 1),
            _ => (int?)null
        };
        if (index.HasValue) { SelectDay(index.Value); e.Handled = true; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(RenderSize));
        if (Days is not { Count: > 0 } days || ActualHeight < 2) return;
        var max = Math.Max(1, days.Max(day => day.Tokens ?? 0));
        var step = ActualWidth / days.Count;
        var width = Math.Min(19, step * .61);
        var outline = new Pen((Brush)FindResource("MutedBrush"), 1.3) { DashStyle = DashStyles.Dash };
        for (var i = 0; i < days.Count; i++)
        {
            var value = days[i].Tokens;
            var height = value is null ? ActualHeight * .48 : value == 0 ? 2 : Math.Max(4, (double)value / max * ActualHeight);
            var bounds = new Rect((i + .5) * step - width / 2, ActualHeight - height, width, height);
            if (_selected >= 0 && _selected != i) dc.PushOpacity(.5);
            if (value.HasValue) dc.DrawRectangle((Brush)FindResource("AccentBrush"), null, bounds);
            else dc.DrawRectangle(null, outline, bounds);
            if (_selected >= 0 && _selected != i) dc.Pop();
        }
    }
}
