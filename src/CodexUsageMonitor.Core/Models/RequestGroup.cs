using CodexUsageMonitor.Core.Services;

namespace CodexUsageMonitor.Core.Models;

// One pass over the canonical filtered events. We retain one summary per session
// and turn; the actual requests are paged from the same index on expansion.
public sealed class RequestGroup(string key = "")
{
    private Dictionary<string, RequestGroup>? _children;
    private long _count, _known, _output, _input, _cached, _priced;
    private decimal _cost;
    private CompletedRolloutTurn? _completion;

    public string Key => key;
    public DateTimeOffset First { get; private set; } = DateTimeOffset.MaxValue;
    public DateTimeOffset Last { get; private set; } = DateTimeOffset.MinValue;
    public string? Model { get; private set; }
    public long TotalTokens { get; private set; }
    public IReadOnlyCollection<RequestGroup> Children => _children is null ? [] : _children.Values;
    public RequestTotals Totals => new(_count, _known > 0 ? _output : null, _known,
        _input > 0 ? 100d * _cached / _input : null, _priced > 0 ? _cost : null, _priced);

    // A date/model filter can remove some requests even when the final event is present.
    public CompletedRolloutTurn? Timing => _completion?.Covers(_count, _known, _output) == true ? _completion : null;

    internal void Add(RequestUsageRow row)
    {
        Include(row);
        var session = Child(row.Usage.SessionCode ?? "");
        session.Include(row);
        var turn = session.Child(row.Usage.TurnKey ?? "");
        turn.Include(row);
        if (row.Usage.CompletedTurn is { } summary && summary.TurnKey == turn.Key)
            turn._completion = summary;
    }

    private RequestGroup Child(string childKey)
    {
        _children ??= new(StringComparer.Ordinal);
        if (!_children.TryGetValue(childKey, out var child)) _children.Add(childKey, child = new(childKey));
        return child;
    }

    private void Include(RequestUsageRow row)
    {
        var usage = row.Usage;
        if (_count == 0) Model = usage.Model;
        else if (Model != usage.Model) Model = null;
        _count++;
        TotalTokens = UsageCalculator.AddTokens(TotalTokens, usage.TotalTokens);
        if (usage.TimestampUtc < First) First = usage.TimestampUtc;
        if (usage.TimestampUtc > Last) Last = usage.TimestampUtc;
        if (usage.HasOutputTokens)
        {
            _known++;
            _output = UsageCalculator.AddTokens(_output, usage.OutputTokens);
        }
        if (usage.CacheHitPercent.HasValue)
        {
            _input = UsageCalculator.AddTokens(_input, usage.InputTokens);
            _cached = UsageCalculator.AddTokens(_cached, usage.CachedInputTokens);
        }
        if (row.EstimatedCostUsd is { } cost)
        {
            _priced++;
            _cost = UsageCalculator.AddCost(_cost, cost);
        }
    }
}
