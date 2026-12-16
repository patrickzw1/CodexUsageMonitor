using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

public static class UsageCalculator
{
    public const int MaxModelNameChars = 256;

    public static UsageAggregation Aggregate(
        IEnumerable<TokenUsageEvent> events,
        IReadOnlyDictionary<string, TokenPrice> prices)
    {
        var observations = events as IReadOnlyCollection<TokenUsageEvent> ?? events.ToArray();
        var rows = observations
            .GroupBy(item => NormalizeModel(item.Model), StringComparer.OrdinalIgnoreCase)
            .Select(group => CreateModelSummary(group.Key, group, prices))
            .OrderByDescending(item => item.TotalTokens)
            .ToArray();

        var input = SaturatingSum(rows.Select(item => item.InputTokens));
        var cached = Math.Min(SaturatingSum(rows.Select(item => item.CachedInputTokens)), input);
        var output = SaturatingSum(rows.Select(item => item.OutputTokens));
        var reasoning = Math.Min(SaturatingSum(rows.Select(item => item.ReasoningTokens)), output);
        var composition = new TokenComposition(
            Math.Max(input - cached, 0),
            cached,
            Math.Max(output - reasoning, 0),
            reasoning)
        {
            InputBreakdownKnown = observations.All(item => item.HasInputTokens) && rows.All(row => !row.IncompleteCacheDetails),
            OutputBreakdownKnown = observations.All(item => item.HasOutputTokens && (item.OutputTokens == 0 || item.HasReasoningTokens))
        };

        // Do not label legacy totals or missing cached/reasoning counts as uncached input or visible output.
        var knownInputs = observations.Where(item => item.HasInputTokens && item.HasCachedInputTokens);
        var knownOutputs = observations.Where(item => item.HasOutputTokens && item.HasReasoningTokens);
        var classified = new TokenComposition(
            SaturatingSum(knownInputs.Select(item => Math.Max(0, item.InputTokens - item.CachedInputTokens))),
            SaturatingSum(knownInputs.Select(item => Math.Min(item.InputTokens, item.CachedInputTokens))),
            SaturatingSum(knownOutputs.Select(item => Math.Max(0, item.OutputTokens - item.ReasoningTokens))),
            SaturatingSum(knownOutputs.Select(item => Math.Min(item.OutputTokens, item.ReasoningTokens))));
        var pricedRows = rows.Where(item => item.EstimatedCostUsd.HasValue).ToArray();
        decimal? cost = pricedRows.Length == 0 ? null : SaturatingDecimalSum(pricedRows.Select(item => item.EstimatedCostUsd!.Value));
        decimal? savings = pricedRows.Length == 0 ? null : SaturatingDecimalSum(pricedRows.Select(item => item.CacheSavingsUsd!.Value));
        decimal? costWithoutCaching = pricedRows.Length == 0 ? null : SaturatingDecimalSum(pricedRows.Select(item => item.CostWithoutCachingUsd!.Value));
        var turns = CompleteTurns(observations).ToArray();
        var measuredTurns = turns.Where(item => item.TurnOutputTokensPerSecond.HasValue).ToArray();

        return new UsageAggregation(
            rows,
            composition,
            SaturatingSum(rows.Select(item => item.TotalTokens)),
            cost,
            savings,
            input <= 0 ? 0 : (double)cached / input * 100)
        {
            ClassifiedComposition = classified,
            EstimatedCostWithoutCachingUsd = costWithoutCaching,
            IncompleteCacheDetails = rows.Any(row => row.IncompleteCacheDetails),
            ObservationCount = observations.Count,
            ConfirmedTurnCount = turns.Length,
            MeasuredTurnCount = measuredTurns.Length,
            WeightedTurnOutputTokensPerSecond = measuredTurns.Length == 0 ? null :
                measuredTurns.Sum(item => (double)item.TurnOutputTokens!.Value) / measuredTurns.Sum(item => item.TurnDurationSeconds!.Value)
        };
    }

    private static IEnumerable<TokenUsageEvent> CompleteTurns(IReadOnlyCollection<TokenUsageEvent> observations)
    {
        // A turn can straddle midnight. Counting its last request alone would import
        // both the preceding month's output and its duration into this month's speed.
        var totals = new Dictionary<string, (int Count, int Known, long Output)>(StringComparer.Ordinal);
        foreach (var item in observations)
        {
            if (item.TurnKey is not { } key) continue;
            var sum = totals.GetValueOrDefault(key);
            totals[key] = (sum.Count + 1, sum.Known + (item.HasOutputTokens ? 1 : 0), AddTokens(sum.Output, item.OutputTokens));
        }
        foreach (var item in observations.Where(x => x.HasCompletedTurn).DistinctBy(x => x.CompletedTurn!.TurnKey))
        {
            var turn = item.CompletedTurn!;
            // Legacy summaries predate the per-request links and retained only the final event.
            if (turn.RequestCount is null || totals.TryGetValue(turn.TurnKey, out var sum)
                && turn.Covers(sum.Count, sum.Known, sum.Output)) yield return item;
        }
    }

    internal static RequestUsageRow PriceRequest(TokenUsageEvent item, IReadOnlyDictionary<string, TokenPrice> prices)
    {
        if (!TryGetPrice(item.Model, prices, out var price)) return new(item, null, null);
        // The threshold applies to a single prompt (including its cached prefix), never a roll-up.
        if (item.InputTokens > 272_000 && PriceCatalogService.HasLongContextRate(price.Model))
        {
            if (item.ObservationKind != UsageObservationKind.SingleReport) return new(item, price, null);
            try { price = new(price.Model, 2 * price.InputPerMillion, 2 * price.CachedInputPerMillion, 1.5m * price.OutputPerMillion); }
            catch (OverflowException) { return new(item, null, null); }
        }
        var cost = item.HasCostBreakdown
            ? EstimateCost(item.InputTokens, item.CachedInputTokens, item.OutputTokens, price)
            : (decimal?)null;
        return new(item, price, cost);
    }

    public static WeeklyPace CalculateWeeklyPace(RateLimitWindowSnapshot? weekly, DateTimeOffset now)
    {
        if (weekly?.ResetsAt is null
            || weekly.WindowDurationMinutes is null
            || weekly.WindowDurationMinutes <= 0
            || weekly.WindowDurationMinutes > 60L * 24 * 31
            || weekly.UsedPercent is null)
        {
            return WeeklyPace.Unavailable;
        }

        DateTimeOffset start;
        try
        {
            start = weekly.ResetsAt.Value.AddMinutes(-weekly.WindowDurationMinutes.Value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return WeeklyPace.Unavailable;
        }
        var duration = weekly.ResetsAt.Value - start;
        var elapsed = now - start;
        if (elapsed <= TimeSpan.Zero || duration <= TimeSpan.Zero)
        {
            return WeeklyPace.Unavailable;
        }

        var elapsedPercent = Math.Clamp(elapsed.TotalSeconds / duration.TotalSeconds * 100, 0.1, 100);
        var projected = Math.Clamp(weekly.UsedPercent.Value / (elapsedPercent / 100), 0, 999);
        return new WeeklyPace(projected, projected >= 100, elapsedPercent);
    }

    private static ModelUsageSummary CreateModelSummary(
        string model,
        IEnumerable<TokenUsageEvent> events,
        IReadOnlyDictionary<string, TokenPrice> prices)
    {
        var items = events.ToArray();
        var input = SaturatingSum(items.Select(item => item.InputTokens));
        var cached = Math.Min(SaturatingSum(items.Select(item => item.CachedInputTokens)), input);
        var output = SaturatingSum(items.Select(item => item.OutputTokens));
        var reasoning = Math.Min(SaturatingSum(items.Select(item => item.ReasoningTokens)), output);
        var total = SaturatingSum(items.Select(item => item.TotalTokens));

        var summary = new ModelUsageSummary(model, input, cached, output, reasoning, total, null)
        {
            // A total-only legacy row contributes no input to the denominator.
            IncompleteCacheDetails = items.Any(item => item.InputTokens > 0 && (!item.HasInputTokens || !item.HasCachedInputTokens))
        };
        long pricedTokens = 0;
        decimal? cost = null;
        decimal savings = 0, withoutCaching = 0;
        foreach (var item in items)
        {
            var row = PriceRequest(item, prices);
            if (row.EstimatedCostUsd is not { } amount || row.Price is not { } price) continue;
            pricedTokens = AddTokens(pricedTokens, item.TotalTokens);
            cost = AddCost(cost ?? 0, amount);
            savings = AddCost(savings, ScaledTokenCost(item.CachedInputTokens, price.InputPerMillion - price.CachedInputPerMillion));
            withoutCaching = AddCost(withoutCaching, EstimateCost(item.InputTokens, 0, item.OutputTokens, price));
        }
        if (!cost.HasValue) return summary;
        return summary with
        {
            PricedTokens = pricedTokens,
            EstimatedCostUsd = cost,
            CacheSavingsUsd = savings,
            CostWithoutCachingUsd = withoutCaching
        };
    }

    private static decimal EstimateCost(long input, long cached, long output, TokenPrice price)
    {
        var inputCost = AddCost(ScaledTokenCost(input - cached, price.InputPerMillion),
            ScaledTokenCost(cached, price.CachedInputPerMillion));
        return AddCost(inputCost, ScaledTokenCost(output, price.OutputPerMillion));
    }

    private static decimal ScaledTokenCost(long tokens, decimal perMillion)
    {
        if (tokens <= 0 || perMillion <= 0) return 0;
        try { return checked(tokens / 1_000_000m * perMillion); }
        catch (OverflowException) { return decimal.MaxValue; }
    }

    internal static decimal AddCost(decimal total, decimal value)
    {
        try { return checked(total + value); }
        catch (OverflowException) { return decimal.MaxValue; }
    }

    private static decimal SaturatingDecimalSum(IEnumerable<decimal> values) => values.Aggregate(0m, AddCost);

    private static bool TryGetPrice(
        string model,
        IReadOnlyDictionary<string, TokenPrice> prices,
        out TokenPrice price)
    {
        if (prices.TryGetValue(model, out price!))
        {
            return true;
        }

        var normalized = NormalizeModel(model);
        return prices.TryGetValue(normalized, out price!);
    }

    public static string NormalizeModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return "unknown";
        }

        var trimmed = model.Trim();
        return (trimmed.Length <= MaxModelNameChars ? trimmed : trimmed[..MaxModelNameChars]).ToLowerInvariant();
    }

    internal static long AddTokens(long total, long value) =>
        value <= 0 ? total : long.MaxValue - total < value ? long.MaxValue : total + value;

    public static long SaturatingSum(IEnumerable<long> values) => values.Aggregate(0L, AddTokens);
}
