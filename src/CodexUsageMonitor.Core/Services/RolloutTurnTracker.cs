using System.Text.Json;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

// Only opaque identifiers and numeric observations survive an incremental scan.
public sealed record RolloutTurnCheckpoint
{
    public required string Key { get; init; }
    public DateTimeOffset? StartMarker { get; init; }
    public long? StartedAt { get; init; }
    public bool HasContext { get; set; }
    public bool Ambiguous { get; set; }
    public int RecordCount { get; set; }
    public long RecordOutput { get; set; }
    public string? LastResponseHash { get; set; }
    public string? LastRecordSignature { get; set; }
    public string? RecordChain { get; set; }
    public int ObservationCount { get; set; }
    public long ObservedOutput { get; set; }
    public string? LastEventKey { get; set; }
    public string? ObservationChain { get; set; }
}

internal sealed class RolloutTurnTracker(RolloutTurnCheckpoint? checkpoint, string? contextKey)
{
    internal RolloutTurnCheckpoint? Active { get; private set; } = checkpoint is null ? null : checkpoint with { };
    internal string? ContextKey { get; private set; } = contextKey;
    // Grouping requires an explicit start and matching context. Timings additionally
    // require both usage streams to agree through completion.
    internal string? ResolveKey(JsonElement tokenPayload, string? sessionHash)
    {
        if (Active is not { HasContext: true } turn || turn.Key != ContextKey) return null;
        if (!tokenPayload.TryGetProperty("turn_id", out _)
            || KeyOf(tokenPayload, sessionHash) == turn.Key) return turn.Key;
        Invalidate();
        return null;
    }

    private static string? KeyOf(JsonElement payload, string? sessionHash) =>
        sessionHash is not null && RolloutParser.ReadString(payload, "turn_id") is { Length: > 0 and <= RolloutParser.MaxSessionIdChars } id
            ? RolloutParser.Hash(sessionHash + "|" + id) : null;

    internal void Invalidate()
    {
        if (Active is not null) Active.Ambiguous = true;
    }

    internal CompletedRolloutTurn? ObserveMarker(JsonElement root, string? sessionHash)
    {
        var type = RolloutParser.ReadString(root, "type");
        if (type == "session_meta") { Active = null; ContextKey = null; return null; }
        if (sessionHash is null || type is not ("event_msg" or "turn_context" or "token_usage_record")
            || !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return null;

        var marker = type == "event_msg" ? RolloutParser.ReadString(payload, "type") : type;
        if (marker is not ("task_started" or "turn_started" or "task_complete" or "turn_complete" or "turn_aborted"
            or "turn_context" or "token_usage_record")) return null;
        var key = KeyOf(payload, sessionHash);
        if (marker == "turn_context")
        {
            ContextKey = key;
            if (Active is { } current)
            {
                if (key == current.Key) current.HasContext = true;
                else Invalidate();
            }
            return null;
        }
        if (marker is "task_started" or "turn_started")
        {
            var overlapping = Active is not null;
            Active = key is null ? null : new RolloutTurnCheckpoint
            {
                Key = key, StartMarker = RolloutParser.ReadTimestamp(root), StartedAt = Number(payload, "started_at"),
                Ambiguous = overlapping, HasContext = ContextKey == key
            };
            return null;
        }
        if (Active is not { } turn) return null;
        if (marker == "turn_aborted") { Active = null; return null; }
        if (key != turn.Key) { ContextKey = null; Invalidate(); return null; }
        if (marker == "token_usage_record")
        {
            ObserveResponse(turn, sessionHash, payload);
            return null;
        }

        Active = null;
        if (turn.Ambiguous || !turn.HasContext || turn.RecordCount == 0 || turn.LastEventKey is null
            || turn.RecordCount != turn.ObservationCount || turn.RecordOutput != turn.ObservedOutput
            || turn.RecordChain != turn.ObservationChain
            || (payload.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)) return null;

        // A token_count has no request ID. Only anchor the separate turn summary when the reported
        // requests, their output sum and the ordered sequence of usage breakdowns agree across both official streams.
        var seconds = DurationSeconds(turn, root, payload);
        var firstMs = Number(payload, "time_to_first_token_ms");
        var first = firstMs >= 0 && firstMs / 1000.0 <= seconds ? firstMs / 1000.0 : null;
        return new(turn.Key, turn.LastEventKey, turn.RecordOutput, seconds, first, turn.RecordCount);
    }

    private static void ObserveResponse(RolloutTurnCheckpoint turn, string sessionHash, JsonElement payload)
    {
        var thread = RolloutParser.ReadString(payload, "thread_id");
        var response = RolloutParser.ReadString(payload, "response_id");
        var usage = RolloutParser.ReadUsage(payload, "usage");
        var cumulative = RolloutParser.ReadUsage(payload, "turn_token_usage");
        if (RolloutParser.SessionHash(thread) != sessionHash
            || response is not { Length: > 0 and <= RolloutParser.MaxSessionIdChars }
            || usage is null || cumulative is null || !usage.Fields.HasFlag(UsageFields.Output) || !cumulative.Fields.HasFlag(UsageFields.Output))
        {
            turn.Ambiguous = true;
            return;
        }
        var responseHash = RolloutParser.Hash(response);
        if (responseHash == turn.LastResponseHash)
        {
            if (usage.Signature != turn.LastRecordSignature || cumulative.Output != turn.RecordOutput) turn.Ambiguous = true;
            return;
        }
        if (cumulative.Output != turn.RecordOutput + usage.Output) turn.Ambiguous = true;
        turn.RecordCount++;
        turn.RecordOutput = cumulative.Output;
        turn.LastRecordSignature = usage.Signature;
        turn.RecordChain = RolloutParser.Hash(turn.RecordChain + "|" + usage.Signature);
        turn.LastResponseHash = responseHash;
    }

    internal void ObserveUsage(TokenUsageEvent item, string signature)
    {
        if (Active is not { } turn) return;
        if (!turn.HasContext || item.ObservationKind != UsageObservationKind.SingleReport || !item.HasOutputTokens
            || turn.ObservedOutput > RolloutParser.MaxTokenValue - item.OutputTokens)
        {
            turn.Ambiguous = true;
            return;
        }
        turn.ObservationCount++;
        turn.ObservedOutput += item.OutputTokens;
        turn.LastEventKey = item.EventKey;
        turn.ObservationChain = RolloutParser.Hash(turn.ObservationChain + "|" + signature);
    }

    private static double? DurationSeconds(RolloutTurnCheckpoint turn, JsonElement root, JsonElement payload)
    {
        var endMarker = RolloutParser.ReadTimestamp(root);
        var declaredStart = Number(payload, "started_at");
        var declaredEnd = Number(payload, "completed_at");
        var start = declaredStart ?? turn.StartedAt;
        if (endMarker < turn.StartMarker || (turn.StartedAt.HasValue && declaredStart.HasValue
            && Math.Abs((double)turn.StartedAt.Value - declaredStart.Value) > 1) || declaredEnd < start) return null;
        if (Number(payload, "duration_ms") is { } ms)
        {
            var seconds = ms / 1000.0;
            // Unix endpoints have whole-second precision. JSONL write timestamps may arrive later than the lifecycle events.
            if (ms <= 0 || (start.HasValue && declaredEnd.HasValue
                && Math.Abs(((double)declaredEnd.Value - start.Value) - seconds) > 1)) return null;
            return seconds;
        }
        if (start.HasValue && declaredEnd > start) return (double)declaredEnd.Value - start.Value;
        return endMarker > turn.StartMarker ? (endMarker - turn.StartMarker)?.TotalSeconds : null;
    }

    private static long? Number(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : null;
}
