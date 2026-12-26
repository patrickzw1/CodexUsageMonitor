using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

public sealed record RolloutParserCheckpoint(
    string CurrentModel,
    [property: JsonIgnore] string? SessionId,
    string LastCumulativeSignature,
    long? PreviousInput,
    long? PreviousCachedInput,
    long? PreviousOutput,
    long? PreviousReasoning,
    long? PreviousTotal)
{
    public long? SessionMetaOffset { get; init; }
    public int PreviousReportedFields { get; init; }
    public bool PreviousHasReportedTotal { get; init; }
    public long? AccountedCumulativeTokens { get; init; }
    public long? LastComparableTotal { get; init; }
    public RolloutTurnCheckpoint? ActiveTurn { get; init; }
    public string? ContextTurnKey { get; init; }

    public static RolloutParserCheckpoint Empty(string sourceId)
        => new("unknown", sourceId, string.Empty, null, null, null, null, null);
}

public sealed record RolloutParseResult(
    long ProcessedOffset,
    RolloutParserCheckpoint Checkpoint,
    int OversizedLineCount,
    int InvalidLineCount);

public sealed class RolloutParser
{
    public const int ParserVersion = 6;
    public const int MaxLineBytes = 1024 * 1024;
    public const int BatchSize = 256;
    public const long MaxTokenValue = 10_000_000_000_000;
    public const int MaxSessionIdChars = 256;

    private readonly ArrayPool<byte> _bufferPool;

    public RolloutParser()
        : this(ArrayPool<byte>.Shared)
    {
    }

    internal RolloutParser(ArrayPool<byte> bufferPool)
    {
        _bufferPool = bufferPool;
    }

    public IReadOnlyList<TokenUsageEvent> Parse(Stream stream, string sourceId)
    {
        var events = new List<TokenUsageEvent>();
        var turns = new Dictionary<string, CompletedRolloutTurn>();
        ParseAsync(
                stream,
                sourceId,
                stream.Position,
                RolloutParserCheckpoint.Empty(sourceId),
                (batch, _) =>
                {
                    events.AddRange(batch);
                    return Task.CompletedTask;
                }, writeTurnsAsync: (batch, _) =>
                {
                    foreach (var turn in batch) turns[turn.EventKey] = turn;
                    return Task.CompletedTask;
                })
            .GetAwaiter()
            .GetResult();
        return events.Select(item => turns.TryGetValue(item.EventKey, out var turn)
            ? item with { CompletedTurn = turn } : item).ToArray();
    }

    public async Task<RolloutParseResult> ParseAsync(
        Stream stream,
        string sourceId,
        long baseOffset,
        RolloutParserCheckpoint checkpoint,
        Func<IReadOnlyList<TokenUsageEvent>, CancellationToken, Task> writeBatchAsync,
        CancellationToken cancellationToken = default,
        Func<IReadOnlyList<CompletedRolloutTurn>, CancellationToken, Task>? writeTurnsAsync = null)
    {
        var currentModel = checkpoint.CurrentModel;
        var sessionId = checkpoint.SessionId ?? sourceId;
        var sessionMetaOffset = checkpoint.SessionMetaOffset;
        var sessionHash = sessionMetaOffset.HasValue ? SessionHash(sessionId) : null;
        var turns = new RolloutTurnTracker(checkpoint.ActiveTurn, checkpoint.ContextTurnKey);
        var completedTurns = new List<CompletedRolloutTurn>();
        var counters = new CumulativeCounters(checkpoint);
        var batch = new List<TokenUsageEvent>(BatchSize);
        var processedOffset = baseOffset;
        var oversizedLines = 0;
        var invalidLines = 0;
        using var reader = new BoundedUtf8LineReader(stream, MaxLineBytes, baseOffset, _bufferPool);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (line.IsOversized)
            {
                oversizedLines++;
                if (!line.IsTerminated)
                {
                    break;
                }
                turns.Invalidate();

                processedOffset = line.EndOffset;
                continue;
            }

            if (IsJsonWhitespace(line.Bytes.Span))
            {
                processedOffset = line.EndOffset;
                continue;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line.Bytes);
            }
            catch (JsonException)
            {
                invalidLines++;
                if (!line.IsTerminated)
                {
                    break;
                }
                turns.Invalidate();

                processedOffset = line.EndOffset;
                continue;
            }

            using (document)
            {
                try
                {
                    var root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        invalidLines++;
                        turns.Invalidate();
                        processedOffset = line.EndOffset;
                        continue;
                    }

                    if (ReadString(root, "type") == "session_meta")
                    {
                        var foundSession = ReadSessionId(root);
                        if (sessionId != (foundSession ?? sourceId))
                        {
                            currentModel = "unknown";
                            counters = new CumulativeCounters(RolloutParserCheckpoint.Empty(sourceId));
                        }

                        sessionId = foundSession ?? sourceId;
                        sessionHash = SessionHash(foundSession);
                        sessionMetaOffset = foundSession is null ? null : line.StartOffset;
                    }
                    else if (ReadString(root, "type") == "turn_context")
                    {
                        currentModel = root.TryGetProperty("payload", out var context) && context.ValueKind == JsonValueKind.Object
                            ? UsageCalculator.NormalizeModel(ReadString(context, "model"))
                            : "unknown";
                    }

                    if (turns.ObserveMarker(root, sessionHash) is { } completed && writeTurnsAsync is not null)
                    {
                        completedTurns.Add(completed);
                        if (completedTurns.Count >= BatchSize)
                        {
                            await writeTurnsAsync(completedTurns.ToArray(), cancellationToken);
                            completedTurns.Clear();
                        }
                    }

                    if (!IsTokenCount(root, out var tokenPayload)
                        || !tokenPayload.TryGetProperty("info", out var info)
                        || info.ValueKind != JsonValueKind.Object)
                    {
                        processedOffset = line.EndOffset;
                        continue;
                    }

                    var timestamp = ReadTimestamp(root);
                    if (timestamp is null)
                    {
                        invalidLines++;
                        processedOffset = line.EndOffset;
                        continue;
                    }

                    var total = ReadUsage(info, "total_token_usage");
                    var last = ReadUsage(info, "last_token_usage");
                    if (IsContextSnapshot(info, last))
                    {
                        // Advance only the cumulative checkpoint, preserving credits for standalone reports.
                        counters.Observe(total, null, out _);
                        processedOffset = line.EndOffset;
                        continue;
                    }
                    var cumulativeSignature = total?.Signature ?? $"offset:{line.StartOffset}";
                    var usage = counters.Observe(total, last, out var kind);
                    if (usage is null || !TryResolveTotal(usage, out var totalTokens) || totalTokens == 0)
                    {
                        processedOffset = line.EndOffset;
                        continue;
                    }

                    var eventKey = Hash($"{sessionId}|{cumulativeSignature}|{timestamp.Value:O}|{currentModel}");
                    var knownFields = usage.Fields;
                    if (usage.CachedInput > usage.Input) knownFields &= ~UsageFields.CachedInput;
                    if (usage.Reasoning > usage.Output) knownFields &= ~UsageFields.Reasoning;
                    var item = new TokenUsageEvent(
                        sourceId,
                        eventKey,
                        timestamp.Value.ToUniversalTime(),
                        currentModel,
                        usage.Input,
                        Math.Clamp(usage.CachedInput, 0, usage.Input),
                        usage.Output,
                        Math.Clamp(usage.Reasoning, 0, usage.Output),
                        totalTokens)
                    {
                        SessionHash = sessionHash,
                        TurnKey = kind == UsageObservationKind.SingleReport ? turns.ResolveKey(tokenPayload, sessionHash) : null,
                        ObservationKind = kind,
                        ReportedFields = knownFields
                    };
                    turns.ObserveUsage(item, usage.Signature);
                    batch.Add(item);

                    if (batch.Count >= BatchSize)
                    {
                        await writeBatchAsync(batch.ToArray(), cancellationToken);
                        batch.Clear();
                    }
                }
                catch (Exception exception) when (exception is JsonException or FormatException or ArgumentOutOfRangeException or OverflowException)
                {
                    invalidLines++;
                    turns.Invalidate();
                }
            }

            processedOffset = line.EndOffset;
        }

        if (batch.Count > 0)
        {
            await writeBatchAsync(batch, cancellationToken);
        }
        if (completedTurns.Count > 0 && writeTurnsAsync is not null)
            await writeTurnsAsync(completedTurns, cancellationToken);

        var finalCheckpoint = new RolloutParserCheckpoint(
            currentModel,
            sessionId,
            counters.Signature,
            counters.Previous?.Input,
            counters.Previous?.CachedInput,
            counters.Previous?.Output,
            counters.Previous?.Reasoning,
            counters.Previous?.Total)
        {
            SessionMetaOffset = sessionMetaOffset,
            PreviousReportedFields = (int)(counters.Previous?.Fields ?? UsageFields.None),
            PreviousHasReportedTotal = counters.Previous?.HasReportedTotal ?? false,
            AccountedCumulativeTokens = counters.Accounted,
            LastComparableTotal = counters.LastAbsolute,
            ActiveTurn = turns.Active,
            ContextTurnKey = turns.ContextKey
        };
        return new RolloutParseResult(processedOffset, finalCheckpoint, oversizedLines, invalidLines);
    }

    public static string CreateSourceId(string path)
        => Hash(Path.GetFullPath(path).ToUpperInvariant());

    // The original event-key formula includes the raw session ID. Restore it from the already
    // fingerprint-verified source on append so old archived copies still deduplicate, without storing that ID.
    internal async Task<string?> ReadCheckpointSessionAsync(Stream stream, long offset, CancellationToken cancellationToken)
    {
        if (offset < 0 || offset >= stream.Length) return null;
        stream.Position = offset;
        using var reader = new BoundedUtf8LineReader(stream, MaxLineBytes, offset, _bufferPool);
        if (await reader.ReadLineAsync(cancellationToken) is not { IsOversized: false } line) return null;
        try
        {
            using var document = JsonDocument.Parse(line.Bytes);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && ReadString(root, "type") == "session_meta"
                ? ReadSessionId(root) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? ReadSessionId(JsonElement root) =>
        root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
        && ReadString(payload, "id") is { Length: > 0 and <= MaxSessionIdChars } id
        && !string.IsNullOrWhiteSpace(id) ? id : null;

    internal static string? SessionHash(string? threadId) =>
        Guid.TryParseExact(threadId, "D", out var id) && id != Guid.Empty ? Hash(id.ToString("D")) : null;

    private static bool IsTokenCount(JsonElement root, out JsonElement payload)
    {
        payload = default;
        return ReadString(root, "type") == "event_msg"
               && root.TryGetProperty("payload", out payload)
               && payload.ValueKind == JsonValueKind.Object
               && ReadString(payload, "type") == "token_count";
    }

    internal static DateTimeOffset? ReadTimestamp(JsonElement root)
    {
        var text = ReadString(root, "timestamp") ?? ReadString(root, "created_at");
        if (DateTimeOffset.TryParse(text, out var parsed))
        {
            return parsed;
        }

        if (!root.TryGetProperty("timestamp", out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out var unixMilliseconds))
        {
            return null;
        }

        var minimum = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
        var maximum = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
        return unixMilliseconds >= minimum && unixMilliseconds <= maximum
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds)
            : null;
    }

    internal static UsageNumbers? ReadUsage(JsonElement info, string name)
    {
        if (!info.TryGetProperty(name, out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fields = UsageFields.None;
        return TryReadFirstLong(usage, ref fields, UsageFields.Input, out var input, "input_tokens", "prompt_tokens", "input")
               && TryReadFirstLong(usage, ref fields, UsageFields.CachedInput, out var cached, "cached_input_tokens", "cache_read_input_tokens", "cached_tokens")
               && TryReadFirstLong(usage, ref fields, UsageFields.Output, out var output, "output_tokens", "completion_tokens", "output")
               && TryReadFirstLong(usage, ref fields, UsageFields.Reasoning, out var reasoning, "reasoning_output_tokens", "reasoning_tokens")
               && TryReadFirstLong(usage, ref fields, UsageFields.None, out var total, "total_tokens")
            ? new UsageNumbers(input, cached, output, reasoning, total, fields)
                { HasReportedTotal = usage.TryGetProperty("total_tokens", out _) }
            : null;
    }

    // Codex can report a context size or a full window in place of the last request.
    // Require the canonical fields: absent counters, aliases and old total-only reports are not evidence.
    private static bool IsContextSnapshot(JsonElement info, UsageNumbers? last)
    {
        if (last is not { Total: > 0, Input: 0, CachedInput: 0, Output: 0, Reasoning: 0 }) return false;
        var usage = info.GetProperty("last_token_usage");
        return usage.TryGetProperty("input_tokens", out _) && usage.TryGetProperty("cached_input_tokens", out _)
            && usage.TryGetProperty("output_tokens", out _) && usage.TryGetProperty("reasoning_output_tokens", out _)
            && (!usage.TryGetProperty("cache_write_input_tokens", out var write)
                || write.ValueKind == JsonValueKind.Number && write.TryGetInt64(out var count) && count == 0);
    }

    private static bool TryReadFirstLong(JsonElement element, ref UsageFields fields, UsageFields field, out long result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                continue;
            }

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number < 0 || number > MaxTokenValue)
            {
                result = 0;
                return false;
            }

            result = number;
            fields |= field;
            return true;
        }

        result = 0;
        return true;
    }

    private static bool TryResolveTotal(UsageNumbers usage, out long total)
    {
        if (usage.HasReportedTotal || usage.Total > 0)
        {
            total = usage.Total;
            return total <= MaxTokenValue;
        }

        try
        {
            total = checked(usage.Input + usage.Output);
            return total <= MaxTokenValue;
        }
        catch (OverflowException)
        {
            total = 0;
            return false;
        }
    }

    internal static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool IsJsonWhitespace(ReadOnlySpan<byte> value)
    {
        foreach (var item in value)
        {
            if (item is not ((byte)' ' or (byte)'\t' or (byte)'\r'))
            {
                return false;
            }
        }

        return true;
    }

    internal static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    internal sealed record UsageNumbers(long Input, long CachedInput, long Output, long Reasoning, long Total, UsageFields Fields)
    {
        public bool HasReportedTotal { get; init; }
        public long? ComparableTotal => HasReportedTotal ? Total
            : Fields.HasFlag(UsageFields.Input | UsageFields.Output) && Input + Output <= MaxTokenValue ? Input + Output : null;
        public string Signature => $"{Input}:{CachedInput}:{Output}:{Reasoning}:{Total}";

        public bool PrimaryCounterDecreased(UsageNumbers? previous) => previous is not null &&
            ((Fields.HasFlag(UsageFields.Input) && previous.Fields.HasFlag(UsageFields.Input) && Input < previous.Input)
            || (Fields.HasFlag(UsageFields.Output) && previous.Fields.HasFlag(UsageFields.Output) && Output < previous.Output));

        public UsageNumbers DifferenceFrom(UsageNumbers? previous, long? totalDelta)
        {
            var comparable = Fields & (previous?.Fields ?? UsageFields.None);
            long Delta(UsageFields field, long current, long prior)
            {
                if (comparable.HasFlag(field) && current >= prior) return current - prior;
                comparable &= ~field;
                return 0;
            }
            var input = Delta(UsageFields.Input, Input, previous?.Input ?? 0);
            var cached = Delta(UsageFields.CachedInput, CachedInput, previous?.CachedInput ?? 0);
            var output = Delta(UsageFields.Output, Output, previous?.Output ?? 0);
            var reasoning = Delta(UsageFields.Reasoning, Reasoning, previous?.Reasoning ?? 0);
            if (totalDelta is { } tokens && (input + output > tokens
                || (comparable.HasFlag(UsageFields.Input | UsageFields.Output) && input + output != tokens)))
                return new(0, 0, 0, 0, tokens, UsageFields.None) { HasReportedTotal = true };
            return new(input, cached, output, reasoning, totalDelta ?? input + output, comparable) { HasReportedTotal = true };
        }
    }

    // Component counters are comparable only on adjacent reports. The separately checkpointed
    // overall amount also includes partial intervals, so a returning absolute total only adds the unseen remainder.
    private sealed class CumulativeCounters
    {
        public string Signature { get; private set; }
        public UsageNumbers? Previous { get; private set; }
        public long? Accounted { get; private set; }
        public long? LastAbsolute { get; private set; }

        public CumulativeCounters(RolloutParserCheckpoint checkpoint)
        {
            Signature = checkpoint.LastCumulativeSignature;
            if (checkpoint.PreviousInput.HasValue)
                Previous = new(checkpoint.PreviousInput.Value, checkpoint.PreviousCachedInput ?? 0, checkpoint.PreviousOutput ?? 0,
                    checkpoint.PreviousReasoning ?? 0, checkpoint.PreviousTotal ?? 0, (UsageFields)checkpoint.PreviousReportedFields)
                    { HasReportedTotal = checkpoint.PreviousHasReportedTotal || checkpoint.PreviousTotal > 0 };
            Accounted = checkpoint.AccountedCumulativeTokens ?? Previous?.ComparableTotal;
            LastAbsolute = checkpoint.LastComparableTotal ?? Previous?.ComparableTotal;
        }

        public UsageNumbers? Observe(UsageNumbers? total, UsageNumbers? last, out UsageObservationKind kind)
        {
            kind = UsageObservationKind.SingleReport;
            if (total is not null && !total.HasReportedTotal && (total.Fields & (UsageFields.Input | UsageFields.Output)) == 0)
                total = null;
            if (total is null)
            {
                if (last is not null && TryResolveTotal(last, out var single) && single > 0)
                {
                    Accounted = Math.Min(MaxTokenValue, (Accounted ?? 0) + single);
                    Previous = null;
                }
                return last;
            }

            var absolute = total.ComparableTotal;
            var previous = Previous;
            Previous = total;
            var repeated = absolute.HasValue && LastAbsolute.HasValue
                ? absolute.Value == LastAbsolute.Value
                : previous is not null && Signature == total.Signature
                    && previous.Fields == total.Fields && previous.HasReportedTotal == total.HasReportedTotal;
            Signature = total.Signature;
            if (repeated)
            {
                // A replayed older snapshot may lag standalone reports already counted.
                if (absolute < Accounted) Previous = null;
                return null;
            }

            // When both totals cover the same population, their order takes precedence over a changed breakdown.
            var reset = absolute.HasValue && LastAbsolute.HasValue
                ? absolute.Value < LastAbsolute.Value : total.PrimaryCounterDecreased(previous);
            var baseline = !Accounted.HasValue || reset;
            var usage = last;
            if (usage is null)
            {
                kind = baseline ? UsageObservationKind.CumulativeBaseline : UsageObservationKind.IntervalDelta;
                usage = baseline ? total : total.DifferenceFrom(previous,
                    absolute.HasValue ? Math.Max(0, absolute.Value - Accounted!.Value) : null);
            }
            if (reset) { Accounted = null; LastAbsolute = null; }
            if (TryResolveTotal(usage, out var counted))
                Accounted = Math.Min(MaxTokenValue, (Accounted ?? 0) + counted);
            if (absolute.HasValue)
            {
                LastAbsolute = absolute;
                Accounted = Math.Max(Accounted ?? 0, absolute.Value);
            }
            else if (last is not null)
            {
                // A single report deliberately excludes spending before that report, even when the
                // accompanying cumulative snapshot only establishes a lower bound on that earlier balance.
                Accounted = Math.Max(Accounted ?? 0, Math.Min(MaxTokenValue, total.Input + total.Output));
            }
            return usage;
        }
    }

    private sealed record Utf8Line(ReadOnlyMemory<byte> Bytes, long StartOffset, long EndOffset, bool IsTerminated, bool IsOversized);

    private sealed class BoundedUtf8LineReader : IDisposable
    {
        private readonly Stream _stream;
        private readonly int _maxLineBytes;
        private readonly ArrayPool<byte> _bufferPool;
        private readonly byte[] _readBuffer;
        private readonly byte[] _lineBuffer;
        private int _readPosition;
        private int _readLength;
        private int _lineLength;
        private bool _oversized;
        private long _offset;
        private long _lineStart;

        public BoundedUtf8LineReader(Stream stream, int maxLineBytes, long baseOffset, ArrayPool<byte> bufferPool)
        {
            _stream = stream;
            _maxLineBytes = maxLineBytes;
            _bufferPool = bufferPool;
            _readBuffer = bufferPool.Rent(64 * 1024);
            try
            {
                _lineBuffer = bufferPool.Rent(maxLineBytes);
            }
            catch
            {
                bufferPool.Return(_readBuffer, clearArray: true);
                throw;
            }

            _offset = baseOffset;
            _lineStart = baseOffset;
        }

        public async ValueTask<Utf8Line?> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                if (_readPosition >= _readLength)
                {
                    _readLength = await _stream.ReadAsync(_readBuffer, cancellationToken);
                    _readPosition = 0;
                    if (_readLength == 0)
                    {
                        if (_lineLength == 0 && !_oversized)
                        {
                            return null;
                        }

                        return CompleteLine(isTerminated: false);
                    }
                }

                var value = _readBuffer[_readPosition++];
                _offset++;
                if (value == (byte)'\n')
                {
                    return CompleteLine(isTerminated: true);
                }

                if (_oversized)
                {
                    continue;
                }

                if (_lineLength >= _maxLineBytes)
                {
                    _oversized = true;
                    continue;
                }

                _lineBuffer[_lineLength++] = value;
            }
        }

        private Utf8Line CompleteLine(bool isTerminated)
        {
            var length = _lineLength;
            if (length > 0 && _lineBuffer[length - 1] == (byte)'\r')
            {
                length--;
            }

            var line = new Utf8Line(
                _oversized ? ReadOnlyMemory<byte>.Empty : _lineBuffer.AsMemory(0, length),
                _lineStart,
                _offset,
                isTerminated,
                _oversized);
            _lineLength = 0;
            _oversized = false;
            _lineStart = _offset;
            return line;
        }

        public void Dispose()
        {
            _bufferPool.Return(_lineBuffer, clearArray: true);
            _bufferPool.Return(_readBuffer, clearArray: true);
        }
    }
}
