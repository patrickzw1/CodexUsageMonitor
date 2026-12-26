using CodexUsageMonitor.Core.Models;
using System.Windows.Input;

namespace CodexUsageMonitor.ViewModels;

public sealed record ModelUsageRowViewModel(
    string Model,
    string Tokens,
    string Cache,
    string Cost,
    double SharePercent,
    string ShareText,
    string Color)
{
    public ICommand? OpenRequests { get; init; }
}

public sealed record ResetCreditRowViewModel(
    string Count,
    string Expires,
    string Remaining,
    string Granted,
    string Source);

public sealed record ResetHistoryRowViewModel(
    string Icon,
    string Date,
    string Description,
    string Badge,
    bool IsInferred);

public sealed record DailyUsageRowViewModel(
    string Date,
    string Tokens,
    double RelativeWidth)
{
    public bool IsMissing { get; init; }
    public ICommand? OpenRequests { get; init; }
}

public sealed record TokenPart(string Text, long Count, string Color)
{
    public System.Windows.GridLength Width => new(Count, System.Windows.GridUnitType.Star);
}

public sealed record HistoryTrendData(DateOnly Start, DateOnly End, IReadOnlyList<DailyUsagePoint> Days);

public sealed record AccountMetric(string Label, string Value, string Detail);
