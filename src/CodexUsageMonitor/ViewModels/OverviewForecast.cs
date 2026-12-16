using System.Globalization;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.ViewModels;

public enum ForecastTone { Neutral, Safe, Warning, Critical }

public sealed record OverviewForecast
{
    public int Remaining { get; private init; } = -1;
    public string Elapsed { get; private init; } = "—";
    public string Headline { get; private init; } = "—";
    public string Value { get; private init; } = "";
    public string Message { get; private init; } = "";
    public string Average { get; private init; } = "—";
    public string Budget { get; private init; } = "—";
    public ForecastTone Tone { get; private init; }
    public string Symbol => Tone switch { ForecastTone.Safe => "\uE73E", ForecastTone.Neutral => "\uE946", _ => "\uE7BA" };
    public string NowDate { get; private init; } = "—";
    public string NowTime { get; private init; } = "—";
    public string ResetDate { get; private init; } = "—";
    public string ResetTime { get; private init; } = "—";
    public string EndDate { get; private init; } = "";
    public string EndTime { get; private init; } = "";
    public bool HasEnd => EndDate.Length > 0;
    public double Fraction { get; private init; } = 1;
    public double ElapsedFraction { get; private init; }
    public double EndFraction => ElapsedFraction + (1 - ElapsedFraction) * Fraction;
    public bool ShowResetFallback { get; private init; } = true;

    public static OverviewForecast Create(DashboardSnapshot snapshot, bool english)
    {
        string Date(DateTimeOffset date) => english ? date.ToString("MMM d", CultureInfo.InvariantCulture) : $"{date:M月d日}";
        string Rate(double value) => (value is > 0 and < 0.1 ? "<0.1" : $"{value:0.#}") + (english ? "% / day" : "% / 天");
        string Span(TimeSpan t)
        {
            var hours = (int)t.TotalHours;
            if (hours >= 24)
            {
                var days = english ? $"{t.Days} d" : $"{t.Days} 天";
                return t.Hours == 0 ? days : days + (english ? $" {t.Hours} h" : $" {t.Hours} 小时");
            }
            if (hours > 0) return english ? $"{hours} h {t.Minutes} min" : $"{hours} 小时 {t.Minutes} 分";
            if (t.TotalMinutes < 1) return english ? "<1 min" : "不足 1 分钟";
            return english ? $"{t.TotalMinutes:0} min" : $"{t.TotalMinutes:0} 分钟";
        }

        var now = snapshot.RefreshedAt;
        var week = snapshot.Quota?.General?.Weekly;
        var remaining = week?.RemainingPercent ?? -1;
        var reset = week?.ResetsAt?.ToLocalTime();
        var stale = snapshot.Freshness.IsGeneralWeeklyQuotaStale || snapshot.Freshness.IsGeneralQuotaStale;
        var result = new OverviewForecast
        {
            Remaining = remaining,
            NowDate = Date(now), NowTime = $"{now:HH:mm}",
            ResetDate = reset.HasValue ? Date(reset.Value) : "—", ResetTime = reset?.ToString("HH:mm") ?? "—",
            ShowResetFallback = reset is null || stale,
            Headline = english ? "No forecast yet" : "暂无预测",
            Message = english ? "Waiting for quota data" : "等待额度数据"
        };
        if (stale || reset <= now)
            return result with { Headline = english ? "Awaiting refresh" : "等待刷新", Message = english ? "Forecast paused" : "预测已暂停" };
        if (reset is null || week?.WindowDurationMinutes is not (> 0 and <= 44640)) return result;

        var duration = TimeSpan.FromMinutes(week.WindowDurationMinutes.Value);
        var left = reset.Value - now;
        var elapsed = duration - left;
        if (elapsed < TimeSpan.Zero) return result;
        result = result with { ElapsedFraction = elapsed / duration, Elapsed = english
            ? $"{elapsed.TotalDays:0.#} / {duration.TotalDays:0.#} days"
            : $"已过 {elapsed.TotalDays:0.#} 天 / 共 {duration.TotalDays:0.#} 天" };
        if (remaining < 0) return result;
        result = result with { Budget = Rate(remaining / left.TotalDays) };
        if (remaining == 0)
            return result with { Headline = english ? "Quota exhausted" : "本周额度已用尽", Tone = ForecastTone.Critical,
                Message = english ? $"Resets in {Span(left)}" : $"{Span(left)}后重置", Fraction = 0,
                Average = elapsed > TimeSpan.Zero ? Rate(100 / elapsed.TotalDays) : "—" };
        if (remaining == 100)
            return result with { Headline = english ? "No usage yet" : "本周尚未使用", Average = Rate(0),
                Message = english ? "Forecast starts after first use" : "使用后可查看预测" };
        if (snapshot.WeeklyPace.ProjectedUsedPercent is null || elapsed <= TimeSpan.Zero) return result;

        var daily = (100 - remaining) / elapsed.TotalDays;
        result = result with { Average = Rate(daily) };
        var spare = remaining - daily * left.TotalDays;
        if (spare >= -0.0000001)
            return result with { Headline = english ? "Left at reset" : "重置时预计剩余",
                Value = spare is > 0.0000001 and < 1 ? "<1%" : $"{Math.Floor(spare + 0.0000001):0}%",
                Message = english ? "On track until reset" : "按当前速度可用到重置", Tone = ForecastTone.Safe };

        var untilEnd = TimeSpan.FromDays(remaining / daily);
        var end = (now + untilEnd).ToLocalTime();
        return result with { Headline = english ? "Time left" : "预计还能用", Value = Span(untilEnd),
            Message = english ? $"{Span(left - untilEnd)} before reset" : $"比重置早 {Span(left - untilEnd)}",
            Tone = untilEnd.TotalDays < 1 ? ForecastTone.Critical : ForecastTone.Warning,
            Fraction = untilEnd / left, EndDate = Date(end), EndTime = $"{end:HH:mm}" };
    }
}

public sealed record OverviewDay(string Date, string Amount, long? Tokens)
{
    public string Detail => $"{Date} · {Amount}";
}
