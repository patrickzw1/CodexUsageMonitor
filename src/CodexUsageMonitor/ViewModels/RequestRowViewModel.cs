using System.Globalization;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.ViewModels;

public sealed class RequestRowViewModel(RequestUsageRow row, bool english, string? title = null)
{
    private TokenUsageEvent Usage => row.Usage;
    private DateTimeOffset LocalTime => Usage.TimestampUtc.ToLocalTime();
    public string Day => LocalTime.ToString(english ? "MMM d, yyyy" : "yyyy年M月d日",
        CultureInfo.GetCultureInfo(english ? "en-US" : "zh-CN"));
    public string Time => LocalTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string Session => Usage.SessionCode is { } code
        ? title is null ? code : $"{code} · {title}" : english ? "Unlinked" : "未关联";
    public bool HasTitle => title is not null;
    public double CachePercent => Usage.CacheHitPercent ?? 0;
    public bool HasCacheRate => Usage.CacheHitPercent.HasValue;
    public string Total => Count(Usage.TotalTokens);
    public string TimingStatus => HasTurn && Usage.TurnOutputTokensPerSecond.HasValue ? string.Empty
        : !Usage.HasInputTokens && !Usage.HasOutputTokens ? (english ? "Total only" : "仅总量")
        : SourceLabel.Length > 0 ? SourceLabel
        : HasTurn ? (english ? "Incomplete timing" : "计时不完整")
        : Usage.TurnKey is not null ? (english ? "See turn summary" : "见问答汇总")
        : english ? "No turn timing" : "无整轮计时";
    public string TimeAndSession => Time + " · " + Session;
    public string Model => Usage.Model == "unknown" ? (english ? "Unknown model" : "未知模型") : Usage.Model;
    public string Input => Usage.HasInputTokens ? Count(Usage.InputTokens) : "—";
    public string Cached => Usage.HasCachedInputTokens ? Count(Usage.CachedInputTokens) : "—";
    public string InputAndCache => Input + " / " + Cached;
    public string Output => Usage.HasOutputTokens ? Count(Usage.OutputTokens) : "—";
    public string Reasoning => Usage.HasReasoningTokens ? Count(Usage.ReasoningTokens) : "—";
    public string CacheRate => Usage.CacheHitPercent is { } rate ? $"{rate:0.#}%" : "—";
    public string FirstResponse => Seconds(Usage.TurnFirstModelTokenSeconds);
    public string TurnDuration => Seconds(Usage.TurnDurationSeconds);
    public string TurnSpeed => FormatSpeed(Usage.TurnOutputTokensPerSecond);
    public string TurnOutput => Usage.TurnOutputTokens is { } count ? Count(count) + (english ? " tokens" : " Token") : "—";
    public bool HasTurn => Usage.HasCompletedTurn;
    public bool HasTimeline => Usage.TurnFirstModelTokenSeconds.HasValue && Usage.TurnDurationSeconds > 0;
    public double FirstFraction => HasTimeline ? Usage.TurnFirstModelTokenSeconds!.Value / Usage.TurnDurationSeconds!.Value : 0;
    public string Cost => FormatCost(row.EstimatedCostUsd);
    internal static string FormatGroupCost(RequestTotals summary) =>
        summary.PricedCount > 0 && summary.PricedCount < summary.Count
            ? FormatCost(summary.Cost) + "*" : FormatCost(summary.Cost);
    internal static string FormatCost(decimal? amount) => amount switch
    {
        null => "—",
        > 0m and < 0.00005m => "< $0.0001",
        var cost => "$" + cost.Value.ToString("0.0000", CultureInfo.InvariantCulture)
    };

    public string PriceHelp => row.Price is { } price
        ? (english ? "USD per million tokens" : "每百万 Token 的美元单价") + Environment.NewLine
            + (english ? "Uncached input " : "未缓存输入 ") + UnitPrice(price.InputPerMillion) + Environment.NewLine
            + (english ? "Cached input " : "缓存输入 ") + UnitPrice(price.CachedInputPerMillion) + Environment.NewLine
            + (english ? "Output " : "输出 ") + UnitPrice(price.OutputPerMillion)
        : english ? "Model missing from the current price list." : "当前价格表未覆盖此模型。";

    public string PriceFormula => PriceHelp + (row.EstimatedCostUsd.HasValue
        ? Environment.NewLine + (english ? "Uncached input × input rate + cached × cache rate + output × output rate, divided by 1M."
            : "（未缓存输入 × 输入单价 + 缓存 × 缓存单价 + 输出 × 输出单价）÷ 100 万")
        : row.Price is not null ? Environment.NewLine + (english ? "Incomplete breakdown or unknown context tier" : "缺少用量分项或无法判断上下文档位") : "");

    public string SourceLabel => Usage.ObservationKind switch
    {
        UsageObservationKind.SingleReport => string.Empty,
        UsageObservationKind.IntervalDelta => english ? "Interval delta" : "区间增量",
        UsageObservationKind.CumulativeBaseline => english ? "Cumulative baseline" : "累计基线",
        _ => english ? "Unverified source" : "来源待确认"
    };

    public string SourceHelp => Usage.ObservationKind switch
    {
        UsageObservationKind.SingleReport => english ? "Usage reported for this call." : "日志明确报告的单次用量。",
        UsageObservationKind.IntervalDelta => english ? "The change between two cumulative readings may span multiple calls." : "两次累计读数之差，可能涵盖多次调用。",
        UsageObservationKind.CumulativeBaseline => english ? "The first available cumulative reading may span multiple calls." : "首次可用的累计读数，可能涵盖多次调用。",
        _ => english ? "The original report type is unknown." : "旧记录未保留用量来源。"
    };

    public static string FormatSpeed(double? value) => value.HasValue
        ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " tok/s" : "—";
    internal static string Seconds(double? value) => value.HasValue
        ? value.Value.ToString("0.0", CultureInfo.InvariantCulture) + " s" : "—";
    private static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    private static string UnitPrice(decimal value) => "$" + value.ToString("0.00####", CultureInfo.InvariantCulture);
}
