namespace CodexUsageMonitor.Core.Models;

public sealed record AccountSnapshot(string AccountType, string PlanType);

public sealed record RateLimitWindowSnapshot(
    int? UsedPercent,
    long? WindowDurationMinutes,
    DateTimeOffset? ResetsAt)
{
    public int? RemainingPercent => UsedPercent.HasValue
        ? Math.Clamp(100 - UsedPercent.Value, 0, 100)
        : null;
}

public sealed record QuotaBucketSnapshot(
    string LimitId,
    string? LimitName,
    string? PlanType,
    RateLimitWindowSnapshot? FiveHour,
    RateLimitWindowSnapshot? Weekly);

public sealed record ResetCreditSnapshot(
    string Id,
    string Status,
    string ResetType,
    DateTimeOffset GrantedAt,
    DateTimeOffset? ExpiresAt,
    string? Title,
    string? Description);

public sealed record QuotaSnapshot(
    QuotaBucketSnapshot? General,
    // Legacy storage slot; current collection and dashboard application always leave it null.
    QuotaBucketSnapshot? Spark,
    int? ResetCreditCount,
    bool ResetCreditDetailsComplete,
    IReadOnlyList<ResetCreditSnapshot> ResetCredits);

public sealed record DailyUsagePoint(DateOnly Date, long Tokens)
{
    public DateTimeOffset? CapturedAt { get; init; }
    public bool IsCached { get; init; }
}

public sealed record OfficialUsageSnapshot(
    long? LifetimeTokens,
    long? PeakDailyTokens,
    int? CurrentStreakDays,
    int? LongestStreakDays,
    IReadOnlyList<DailyUsagePoint> DailyUsage);

public sealed record AppServerCompleteness(
    bool Account,
    bool GeneralFiveHourQuota,
    bool GeneralWeeklyQuota,
    bool SparkQuota,
    bool ResetCreditCount,
    bool ResetCreditDetails,
    bool UsageSummary,
    bool DailyUsage)
{
    public bool GeneralQuota => GeneralFiveHourQuota || GeneralWeeklyQuota;

    public static AppServerCompleteness None { get; } = new(false, false, false, false, false, false, false, false);
}

public sealed record AppServerSnapshot(
    AccountSnapshot? Account,
    QuotaSnapshot? Quota,
    OfficialUsageSnapshot? Usage,
    DateTimeOffset CapturedAt,
    string? Error)
{
    public AppServerCompleteness Completeness { get; init; } = AppServerCompleteness.None;
    public bool HasDailyUsageResponse { get; init; }
    public bool HasInvalidDailyRows { get; init; }
    public int SuccessfulMethodCount { get; init; }
    public bool ProcessFailure { get; init; }
}

public sealed record TokenUsageEvent(
    string SourceId,
    string EventKey,
    DateTimeOffset TimestampUtc,
    string Model,
    long InputTokens,
    long CachedInputTokens,
    long OutputTokens,
    long ReasoningTokens,
    long TotalTokens)
{
    internal string? SessionHash { get; init; }
    public string? SessionCode { get; init; }
    public UsageObservationKind ObservationKind { get; init; }
    internal UsageFields ReportedFields { get; init; } = UsageFields.All;
    public bool HasInputTokens => ReportedFields.HasFlag(UsageFields.Input);
    public bool HasCachedInputTokens => ReportedFields.HasFlag(UsageFields.CachedInput);
    public bool HasOutputTokens => ReportedFields.HasFlag(UsageFields.Output);
    public bool HasReasoningTokens => ReportedFields.HasFlag(UsageFields.Reasoning);
    internal bool HasCostBreakdown => HasInputTokens && (InputTokens == 0 || HasCachedInputTokens) && HasOutputTokens;
    public double? CacheHitPercent => HasInputTokens && HasCachedInputTokens && InputTokens > 0
        ? 100.0 * CachedInputTokens / InputTokens
        : null;

    internal CompletedRolloutTurn? CompletedTurn { get; init; }
    public bool HasCompletedTurn => CompletedTurn is not null;
    public long? TurnOutputTokens => CompletedTurn?.OutputTokens;
    public double? TurnDurationSeconds => CompletedTurn?.DurationSeconds;
    public double? TurnFirstModelTokenSeconds => CompletedTurn?.FirstModelTokenSeconds;
    public double? TurnOutputTokensPerSecond => TurnDurationSeconds > 0 ? TurnOutputTokens / TurnDurationSeconds : null;
}

public sealed record CompletedRolloutTurn(
    string TurnKey, string EventKey, long? OutputTokens, double? DurationSeconds, double? FirstModelTokenSeconds);

[Flags]
internal enum UsageFields
{
    None = 0, Input = 1, CachedInput = 2, Output = 4, Reasoning = 8,
    All = Input | CachedInput | Output | Reasoning
}

public enum UsageObservationKind
{
    Unknown,
    CumulativeBaseline,
    IntervalDelta,
    SingleReport
}

public sealed record RequestFilter(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    string? SessionCode = null,
    string? Model = null)
{
    public bool Ascending { get; init; }
}

public sealed record RequestCursor(DateTimeOffset TimestampUtc, string EventKey);
public sealed record RequestUsageRow(TokenUsageEvent Usage, TokenPrice? Price, decimal? EstimatedCostUsd);
public sealed record RequestPage(IReadOnlyList<RequestUsageRow> Rows, RequestCursor? NextCursor)
{
    public RequestTotals? Totals { get; init; }
}

public sealed record RequestTotals(long Count, long? Output, long KnownOutputCount, double? CacheRate,
    decimal? Cost, long PricedCount)
{
    internal static RequestTotals Sum(IEnumerable<(RequestUsageRow Row, long Count)> groups)
    {
        long count = 0, known = 0, output = 0, input = 0, cached = 0, priced = 0;
        decimal cost = 0;
        foreach (var (row, size) in groups)
        {
            var usage = row.Usage;
            count += size;
            if (usage.HasOutputTokens)
            {
                output += usage.OutputTokens;
                known += size;
            }
            if (usage.CacheHitPercent.HasValue)
            {
                input += usage.InputTokens;
                cached += usage.CachedInputTokens;
            }
            if (row.EstimatedCostUsd is { } amount)
            {
                cost += amount;
                priced += size;
            }
        }
        return new(count, known > 0 ? output : null, known, input > 0 ? 100d * cached / input : null,
            priced > 0 ? cost : null, priced);
    }
}
public sealed record RequestFilterOptions(IReadOnlyList<string> SessionCodes, IReadOnlyList<string> Models, bool HasUnlinked);

public sealed record TokenPrice(
    string Model,
    decimal InputPerMillion,
    decimal CachedInputPerMillion,
    decimal OutputPerMillion);

public sealed record PricingSnapshot(
    IReadOnlyDictionary<string, TokenPrice> Prices,
    DateTimeOffset UpdatedAt,
    Uri Source,
    bool IsLive,
    string? StatusMessage);

public sealed record ModelUsageSummary(
    string Model,
    long InputTokens,
    long CachedInputTokens,
    long OutputTokens,
    long ReasoningTokens,
    long TotalTokens,
    decimal? EstimatedCostUsd)
{
    public long PricedTokens { get; init; } = EstimatedCostUsd.HasValue ? TotalTokens : 0;
    internal decimal? CacheSavingsUsd { get; init; }
    internal decimal? CostWithoutCachingUsd { get; init; }
    public bool IncompleteCacheDetails { get; init; }
    public double? ReportedCacheHitPercent => !IncompleteCacheDetails && InputTokens > 0 ? CacheHitPercent : null;
    public double CacheHitPercent => InputTokens <= 0
        ? 0
        : Math.Clamp((double)CachedInputTokens / InputTokens * 100, 0, 100);
}

public sealed record TokenComposition(
    long UncachedInputTokens,
    long CachedInputTokens,
    long VisibleOutputTokens,
    long ReasoningTokens)
{
    internal bool InputBreakdownKnown { get; init; } = true;
    internal bool OutputBreakdownKnown { get; init; } = true;
    public long? ReportedUncachedInput => InputBreakdownKnown ? UncachedInputTokens : null;
    public long? ReportedCachedInput => InputBreakdownKnown ? CachedInputTokens : null;
    public long? ReportedVisibleOutput => OutputBreakdownKnown ? VisibleOutputTokens : null;
    public long? ReportedReasoning => OutputBreakdownKnown ? ReasoningTokens : null;
    public long TotalTokens
    {
        get
        {
            try
            {
                return checked(UncachedInputTokens + CachedInputTokens + VisibleOutputTokens + ReasoningTokens);
            }
            catch (OverflowException)
            {
                return long.MaxValue;
            }
        }
    }

    public double UncachedInputPercent => Percentage(UncachedInputTokens);
    public double CachedInputPercent => Percentage(CachedInputTokens);
    public double VisibleOutputPercent => Percentage(VisibleOutputTokens);
    public double ReasoningPercent => Percentage(ReasoningTokens);

    private double Percentage(long value) => TotalTokens <= 0 ? 0 : (double)value / TotalTokens * 100;
}

public sealed record UsageAggregation(
    IReadOnlyList<ModelUsageSummary> Models,
    TokenComposition Composition,
    long TotalTokens,
    decimal? EstimatedCostUsd,
    decimal? EstimatedCacheSavingsUsd,
    double CacheHitPercent)
{
    public TokenComposition? ClassifiedComposition { get; init; }
    public long PricedTokens => Services.UsageCalculator.SaturatingSum(Models.Select(model => model.PricedTokens));
    public decimal? EstimatedCostWithoutCachingUsd { get; init; }
    internal bool IncompleteCacheDetails { get; init; }
    public double? ReportedCacheHitPercent => !IncompleteCacheDetails
        && (Composition.UncachedInputTokens > 0 || Composition.CachedInputTokens > 0) ? CacheHitPercent : null;
    public int ObservationCount { get; init; }
    public int ConfirmedTurnCount { get; init; }
    public int MeasuredTurnCount { get; init; }
    public double? WeightedTurnOutputTokensPerSecond { get; init; }
}

public enum ResetHistoryKind
{
    Granted,
    Used,
    Expired
}

public sealed record ResetHistoryItem(
    ResetHistoryKind Kind,
    DateTimeOffset OccurredAt,
    int Count,
    bool IsInferred,
    string? CreditId);

public sealed record WeeklyPace(
    double? ProjectedUsedPercent,
    bool? WillExhaust,
    double? ElapsedPercent)
{
    public static WeeklyPace Unavailable { get; } = new(null, null, null);
}

public sealed record DashboardSnapshot(
    AccountSnapshot? Account,
    QuotaSnapshot? Quota,
    DateTimeOffset? QuotaUpdatedAt,
    bool IsQuotaStale,
    OfficialUsageSnapshot? OfficialUsage,
    DateTimeOffset? OfficialUsageUpdatedAt,
    bool IsOfficialUsageStale,
    UsageAggregation LocalMonthUsage,
    UsageAggregation LocalTodayUsage,
    UsageAggregation LocalSevenDayUsage,
    UsageAggregation LocalThirtyDayUsage,
    PricingSnapshot Pricing,
    IReadOnlyList<ResetHistoryItem> ResetHistory,
    WeeklyPace WeeklyPace,
    DateTimeOffset RefreshedAt,
    string? Warning)
{
    public DashboardPartitionFreshness Freshness { get; init; } = DashboardPartitionFreshness.Empty;
}

public sealed record DashboardPartitionFreshness(
    DateTimeOffset? GeneralQuotaUpdatedAt,
    bool IsGeneralQuotaStale,
    DateTimeOffset? SparkQuotaUpdatedAt,
    bool IsSparkQuotaStale,
    DateTimeOffset? ResetCreditsUpdatedAt,
    bool IsResetCreditsStale,
    DateTimeOffset? UsageSummaryUpdatedAt,
    bool IsUsageSummaryStale,
    DateTimeOffset? DailyUsageUpdatedAt,
    bool IsDailyUsageStale)
{
    public DateTimeOffset? GeneralFiveHourQuotaUpdatedAt { get; init; }
    public bool IsGeneralFiveHourQuotaStale { get; init; }
    public DateTimeOffset? GeneralWeeklyQuotaUpdatedAt { get; init; }
    public bool IsGeneralWeeklyQuotaStale { get; init; }
    public bool HasCurrentDailyUsageResponse { get; init; }
    public bool HasInvalidDailyRows { get; init; }

    public static DashboardPartitionFreshness Empty { get; } = new(
        null, false, null, false, null, false, null, false, null, false);
}
