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
        var turns = observations.Where(item => item.HasCompletedTurn).DistinctBy(item => item.CompletedTurn!.TurnKey).ToArray();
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

    internal static RequestUsageRow PriceRequest(TokenUsageEvent item, IReadOnlyDictionary<string, TokenPrice> prices)
    {
        if (!TryGetPrice(item.Model, prices, out var price)) return new(item, null, null);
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
        if (!TryGetPrice(model, prices, out var price)) return summary;
        var priced = items.Where(item => item.HasCostBreakdown).ToArray();
        if (priced.Length == 0) return summary;
        var pricedInput = SaturatingSum(priced.Select(item => item.InputTokens));
        var pricedCache = Math.Min(pricedInput, SaturatingSum(priced.Select(item => item.CachedInputTokens)));
        var pricedOutput = SaturatingSum(priced.Select(item => item.OutputTokens));
        return summary with
        {
            PricedTokens = SaturatingSum(priced.Select(item => item.TotalTokens)),
            EstimatedCostUsd = EstimateCost(pricedInput, pricedCache, pricedOutput, price),
            CacheSavingsUsd = ScaledTokenCost(pricedCache, Math.Max(price.InputPerMillion - price.CachedInputPerMillion, 0)),
            CostWithoutCachingUsd = EstimateCost(pricedInput, 0, pricedOutput, price)
        };
    }

    private static decimal EstimateCost(long input, long cached, long output, TokenPrice price)
        => SaturatingDecimalSum([
            ScaledTokenCost(Math.Max(input - cached, 0), price.InputPerMillion),
            ScaledTokenCost(cached, price.CachedInputPerMillion),
            ScaledTokenCost(output, price.OutputPerMillion)]);

    private static decimal ScaledTokenCost(long tokens, decimal perMillion)
    {
        if (tokens <= 0 || perMillion <= 0) return 0;
        try { return checked(tokens / 1_000_000m * perMillion); }
        catch (OverflowException) { return decimal.MaxValue; }
    }

    private static decimal SaturatingDecimalSum(IEnumerable<decimal> values)
    {
        decimal total = 0;
        foreach (var value in values)
        {
            if (value <= 0) continue;
            try { total = checked(total + value); }
            catch (OverflowException) { return decimal.MaxValue; }
        }
        return total;
    }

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

    public static long SaturatingSum(IEnumerable<long> values)
    {
        long total = 0;
        foreach (var value in values)
        {
            if (value <= 0)
            {
                continue;
            }

            if (long.MaxValue - total < value)
            {
                return long.MaxValue;
            }

            total += value;
        }

        return total;
    }
}
