using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace CodexUsageMonitor;

/// <summary>Metrics share one hoverable popup per UI thread. Keyboard focus stays on the metric.</summary>
public static class MetricHint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(MetricHint), new PropertyMetadata(null, OnTextChanged));
    private static readonly ConditionalWeakTable<Dispatcher, Presenter> Presenters = new();

    public static void SetText(DependencyObject target, string? value) => target.SetValue(TextProperty, value);
    public static string? GetText(DependencyObject target) => (string?)target.GetValue(TextProperty);

    private static void OnTextChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not FrameworkElement owner) return;
        AutomationProperties.SetHelpText(owner, e.NewValue as string ?? string.Empty);
        if (e.OldValue is null)
        {
            owner.MouseEnter += MouseEntered;
            owner.MouseLeave += MouseLeft;
            owner.GotKeyboardFocus += FocusEntered;
            owner.LostKeyboardFocus += FocusLeft;
            owner.IsVisibleChanged += VisibilityChanged;
        }
        if (e.NewValue is null)
        {
            owner.MouseEnter -= MouseEntered;
            owner.MouseLeave -= MouseLeft;
            owner.GotKeyboardFocus -= FocusEntered;
            owner.LostKeyboardFocus -= FocusLeft;
            owner.IsVisibleChanged -= VisibilityChanged;
        }
        if (Presenters.TryGetValue(owner.Dispatcher, out var current) && current.Owner == owner)
        {
            if (string.IsNullOrWhiteSpace(e.NewValue as string)) current.Close();
            else current.Show(owner);
        }
    }

    private static void MouseEntered(object sender, MouseEventArgs e) => Show((FrameworkElement)sender);
    private static void MouseLeft(object sender, MouseEventArgs e) => ScheduleClose((FrameworkElement)sender);
    private static void FocusEntered(object sender, KeyboardFocusChangedEventArgs e) => Show((FrameworkElement)sender);
    private static void FocusLeft(object sender, KeyboardFocusChangedEventArgs e) => ScheduleClose((FrameworkElement)sender);
    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var owner = (FrameworkElement)sender;
        if (!owner.IsVisible && Presenters.TryGetValue(owner.Dispatcher, out var current) && current.Owner == owner) current.Close();
    }
    private static void Show(FrameworkElement owner)
    {
        if (owner.IsVisible && !string.IsNullOrWhiteSpace(GetText(owner)))
            Presenters.GetValue(owner.Dispatcher, _ => new Presenter()).Show(owner);
    }
    private static void ScheduleClose(FrameworkElement owner)
    {
        if (Presenters.TryGetValue(owner.Dispatcher, out var current) && current.Owner == owner) current.ScheduleClose();
    }

    internal static bool Dismiss(Dispatcher dispatcher)
    {
        if (!Presenters.TryGetValue(dispatcher, out var current) || current.Owner is null) return false;
        current.Close();
        return true;
    }

    private sealed class Presenter
    {
        // Popup inherits text metrics from its placement target, even across re-use.
        private readonly TextBlock _text = new()
        {
            MaxWidth = 218, FontSize = 13, TextWrapping = TextWrapping.Wrap,
            LineHeight = double.NaN, LineStackingStrategy = LineStackingStrategy.MaxHeight,
            FontWeight = FontWeights.Normal
        };
        private readonly Border _body;
        private readonly Popup _popup;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
        internal FrameworkElement? Owner => _popup.PlacementTarget as FrameworkElement;

        internal Presenter()
        {
            _body = new Border { Child = _text, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            _popup = new Popup { AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 4, StaysOpen = true, Child = _body };
            _text.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            _text.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
            _body.SetResourceReference(Border.BackgroundProperty, "FlyoutSurfaceBrush");
            _body.SetResourceReference(Border.BorderBrushProperty, "FlyoutBorderBrush");
            _body.MouseEnter += (_, _) => _timer.Stop();
            _body.MouseLeave += (_, _) => ScheduleClose();
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                if (Owner is { IsMouseOver: false, IsKeyboardFocusWithin: false } && !_body.IsMouseOver) Close();
            };
        }

        internal void Show(FrameworkElement owner)
        {
            _timer.Stop();
            _text.Text = GetText(owner);
            if (Owner != owner) _popup.IsOpen = false;
            _popup.PlacementTarget = owner;
            _popup.IsOpen = true;
        }

        internal void ScheduleClose() { _timer.Stop(); _timer.Start(); }
        internal void Close()
        {
            _timer.Stop();
            _popup.IsOpen = false;
            _popup.PlacementTarget = null;
            _text.Text = string.Empty;
        }
    }
}
