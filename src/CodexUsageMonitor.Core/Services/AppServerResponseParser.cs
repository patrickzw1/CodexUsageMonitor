using System.Globalization;
using System.Text.Json;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

public sealed record QuotaParseResult(
    QuotaSnapshot? Snapshot,
    bool GeneralFiveHourComplete,
    bool GeneralWeeklyComplete,
    bool SparkComplete,
    bool ResetCreditCountComplete,
    bool ResetCreditDetailsComplete);

public sealed record OfficialUsageParseResult(
    OfficialUsageSnapshot? Snapshot,
    bool SummaryComplete,
    bool DailyUsageRecognized,
    bool DailyUsageComplete)
{
    public bool HasInvalidDailyRows { get; init; }
}

public static class AppServerResponseParser
{
    private const long MaxWindowDurationMinutes = 60L * 24 * 31;

    public static AccountSnapshot? ParseAccount(JsonElement result)
    {
        if (!result.TryGetProperty("account", out var account) || account.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var planType = ReadString(account, "planType");
        return string.IsNullOrWhiteSpace(planType)
            ? null
            : new AccountSnapshot(ReadString(account, "type") ?? "unknown", planType);
    }

    public static QuotaParseResult ParseQuotaDetailed(JsonElement result)
    {
        JsonElement? generalElement = null;
        // Retired buckets are ignored; only the general Codex quota is consumed.

        if (result.TryGetProperty("rateLimitsByLimitId", out var buckets)
            && buckets.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in buckets.EnumerateObject())
            {
                if (property.Name.Equals("codex", StringComparison.OrdinalIgnoreCase) && IsGeneralBucket(property.Value))
                {
                    generalElement = property.Value;
                    break;
                }
            }
        }

        if (generalElement is null
            && result.TryGetProperty("rateLimits", out var legacy)
            && IsGeneralBucket(legacy))
        {
            generalElement = legacy;
        }

        var general = generalElement.HasValue ? ParseBucket(generalElement.Value, "codex") : null;
        var generalWeeklyComplete = general?.Weekly is not null && IsCompleteWindow(general.Weekly);
        var generalFiveHourComplete = general?.FiveHour is not null && IsCompleteWindow(general.FiveHour)
                                      || general?.FiveHour is null
                                      && generalWeeklyComplete
                                      && generalElement.HasValue
                                      && HasOnlyRecognizableQuotaWindows(generalElement.Value);

        int? availableCount = null;
        var countComplete = false;
        var detailsComplete = false;
        var credits = new List<ResetCreditSnapshot>();
        if (result.TryGetProperty("rateLimitResetCredits", out var resetSummary)
            && resetSummary.ValueKind == JsonValueKind.Object)
        {
            availableCount = ReadNonNegativeInt(resetSummary, "availableCount");
            countComplete = availableCount.HasValue;
            if (resetSummary.TryGetProperty("credits", out var creditRows))
            {
                detailsComplete = creditRows.ValueKind == JsonValueKind.Array;
                if (detailsComplete)
                {
                    foreach (var row in creditRows.EnumerateArray())
                    {
                        if (row.ValueKind != JsonValueKind.Object)
                        {
                            detailsComplete = false;
                            continue;
                        }

                        var id = ReadString(row, "id");
                        var grantedAt = ReadUnixSeconds(row, "grantedAt");
                        var status = ReadString(row, "status");
                        var resetType = ReadString(row, "resetType");
                        var expiresAt = ReadUnixSeconds(row, "expiresAt");
                        var hasInvalidExpiry = row.TryGetProperty("expiresAt", out var expiryValue)
                                               && expiryValue.ValueKind is not JsonValueKind.Null
                                               && expiresAt is null;
                        if (string.IsNullOrWhiteSpace(id)
                            || grantedAt is null
                            || string.IsNullOrWhiteSpace(status)
                            || string.IsNullOrWhiteSpace(resetType)
                            || hasInvalidExpiry)
                        {
                            detailsComplete = false;
                            continue;
                        }

                        credits.Add(new ResetCreditSnapshot(
                            id,
                            status,
                            resetType,
                            grantedAt.Value,
                            expiresAt,
                            ReadString(row, "title"),
                            ReadString(row, "description")));
                    }

                    if (availableCount is { } expectedAvailable
                        && credits.Count(item => item.Status.Equals("available", StringComparison.OrdinalIgnoreCase)) < expectedAvailable)
                    {
                        detailsComplete = false;
                    }
                }
            }
        }

        var snapshot = general is null && availableCount is null && !result.TryGetProperty("rateLimitResetCredits", out _)
            ? null
            : new QuotaSnapshot(general, null, availableCount, detailsComplete, credits);
        return new QuotaParseResult(
            snapshot,
            generalFiveHourComplete,
            generalWeeklyComplete,
            false,
            countComplete,
            countComplete && detailsComplete);
    }

    private static bool IsGeneralBucket(JsonElement bucket)
    {
        if (bucket.ValueKind != JsonValueKind.Object) return false;
        if (bucket.TryGetProperty("limitId", out var id) && id.ValueKind != JsonValueKind.Null
            && id.ValueKind != JsonValueKind.String)
            return false;
        return IsGeneralBucketIdentity(ReadString(bucket, "limitId"), ReadString(bucket, "limitName"));
    }

    // Some legacy responses identify a retired model-specific quota solely by its display name.
    internal static bool IsGeneralBucketIdentity(string? id, string? name) =>
        (id is null || string.Equals(id, "codex", StringComparison.OrdinalIgnoreCase))
        && (name is null || !name.Contains("spark", StringComparison.OrdinalIgnoreCase));

    private static bool HasOnlyRecognizableQuotaWindows(JsonElement bucket)
    {
        var recognized = false;
        foreach (var name in new[] { "primary", "secondary" })
        {
            if (!bucket.TryGetProperty(name, out var value))
            {
                continue;
            }

            recognized = true;
            if (value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var window = ParseWindow(value);
            if (!IsCompleteWindow(window) || window.WindowDurationMinutes is not (300 or 10_080))
            {
                return false;
            }
        }

        return recognized;
    }

    public static OfficialUsageParseResult ParseOfficialUsageDetailed(JsonElement result)
    {
        long? lifetime = null;
        long? peak = null;
        int? currentStreak = null;
        int? longestStreak = null;
        var hasSummaryObject = result.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.Object;
        if (hasSummaryObject)
        {
            lifetime = ReadNonNegativeLong(summary, "lifetimeTokens");
            peak = ReadNonNegativeLong(summary, "peakDailyTokens");
            currentStreak = ReadNonNegativeInt(summary, "currentStreakDays");
            longestStreak = ReadNonNegativeInt(summary, "longestStreakDays");
        }

        var totals = new Dictionary<DateOnly, long?>();
        var dailyRowsValid = true;
        var hasDailyArray = result.TryGetProperty("dailyUsageBuckets", out var buckets)
                            && buckets.ValueKind == JsonValueKind.Array;
        if (hasDailyArray)
        {
            foreach (var bucket in buckets.EnumerateArray())
            {
                if (bucket.ValueKind != JsonValueKind.Object)
                {
                    dailyRowsValid = false;
                    continue;
                }

                var dateText = ReadString(bucket, "startDate");
                if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    dailyRowsValid = false;
                    continue;
                }

                // A conflicting or malformed value invalidates just this date, regardless of row order.
                var tokens = ReadNonNegativeLong(bucket, "tokens");
                if (!tokens.HasValue || (totals.TryGetValue(date, out var prior) && prior != tokens))
                {
                    dailyRowsValid = false;
                    tokens = null;
                }
                totals[date] = tokens;
            }
        }

        var daily = totals.Where(pair => pair.Value.HasValue)
            .Select(pair => new DailyUsagePoint(pair.Key, pair.Value!.Value)).ToArray();
        var recognized = hasSummaryObject || hasDailyArray;
        var snapshot = recognized
            ? new OfficialUsageSnapshot(lifetime, peak, currentStreak, longestStreak, daily)
            : null;
        return new OfficialUsageParseResult(
            snapshot,
            hasSummaryObject
            && lifetime.HasValue
            && peak.HasValue
            && currentStreak.HasValue
            && longestStreak.HasValue,
            hasDailyArray,
            hasDailyArray && daily.Length > 0 && dailyRowsValid)
        {
            HasInvalidDailyRows = !dailyRowsValid
        };
    }

    private static QuotaBucketSnapshot ParseBucket(JsonElement element, string fallbackId)
    {
        RateLimitWindowSnapshot? fiveHour = null;
        RateLimitWindowSnapshot? weekly = null;
        foreach (var name in new[] { "primary", "secondary" })
        {
            if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var window = ParseWindow(value);
            if (window.WindowDurationMinutes == 300)
            {
                fiveHour = window;
            }
            else if (window.WindowDurationMinutes == 10_080)
            {
                weekly = window;
            }
        }

        return new QuotaBucketSnapshot(
            ReadString(element, "limitId") ?? fallbackId,
            ReadString(element, "limitName"),
            ReadString(element, "planType"),
            fiveHour,
            weekly);
    }

    private static RateLimitWindowSnapshot ParseWindow(JsonElement element)
        => new(
            ReadPercentage(element, "usedPercent"),
            ReadWindowDuration(element, "windowDurationMins"),
            ReadUnixSeconds(element, "resetsAt"));

    private static bool IsCompleteWindow(RateLimitWindowSnapshot? window)
        => window?.UsedPercent.HasValue == true
           && window.WindowDurationMinutes is > 0 and <= MaxWindowDurationMinutes
           && window.ResetsAt.HasValue;

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static long? ReadLong(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static long? ReadWindowDuration(JsonElement element, string name)
    {
        var value = ReadLong(element, name);
        return value is > 0 and <= MaxWindowDurationMinutes ? value : null;
    }

    private static int? ReadNonNegativeInt(JsonElement element, string name)
    {
        var value = ReadInt(element, name);
        return value is >= 0 ? value : null;
    }

    private static long? ReadNonNegativeLong(JsonElement element, string name)
    {
        var value = ReadLong(element, name);
        return value is >= 0 ? value : null;
    }

    private static int? ReadPercentage(JsonElement element, string name)
    {
        var value = ReadInt(element, name);
        return value is >= 0 and <= 100 ? value : null;
    }

    private static DateTimeOffset? ReadUnixSeconds(JsonElement element, string name)
    {
        var seconds = ReadLong(element, name);
        if (!seconds.HasValue
            || seconds.Value < DateTimeOffset.MinValue.ToUnixTimeSeconds()
            || seconds.Value > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds.Value);
    }
}
