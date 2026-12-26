using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Text.RegularExpressions;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

public sealed class CodexAppServerClient : ICodexAppServerClient
{
    public const int MaxStdoutFrameChars = 1024 * 1024;
    public const int MaxStderrChars = 64 * 1024;
    private const int MaxThreadPages = 20;
    private const int MaxResetDetailsAttempts = 3;
    private static readonly TimeSpan ResetDetailsRetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan DefaultSnapshotTimeout = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan ExitWaitTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StderrWaitTimeout = TimeSpan.FromSeconds(1);
    private static readonly Regex SensitiveValuePattern = new(
        @"sk-(?:(?:proj|svcacct)-)?[A-Za-z0-9_-]{20,}|Authorization\s*:\s*Bearer\s+\S+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PrivatePathPattern = new(
        @"(?:[A-Za-z]:\\Users\\|\\\\)[^\r\n\""']{1,512}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly ICodexExecutableLocator _locator;
    private readonly IAppServerProcessFactory _processFactory;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _snapshotTimeout;

    public CodexAppServerClient(ICodexExecutableLocator locator)
        : this(locator, new SystemAppServerProcessFactory(), DefaultRequestTimeout, DefaultSnapshotTimeout)
    {
    }

    public CodexAppServerClient(
        ICodexExecutableLocator locator,
        IAppServerProcessFactory processFactory,
        TimeSpan requestTimeout,
        TimeSpan snapshotTimeout)
    {
        _locator = locator;
        _processFactory = processFactory;
        _requestTimeout = requestTimeout;
        _snapshotTimeout = snapshotTimeout;
    }

    private async Task<JsonElement> InitializeAsync(IAppServerProcess process, BoundedTextLineReader stdout, CancellationToken token)
    {
        await WriteAsync(process, new
        {
            id = 1,
            method = "initialize",
            @params = new
            {
                clientInfo = new { name = "codex-usage-monitor", title = "Codex Usage Monitor", version = ClientVersion },
                capabilities = (object?)null
            }
        }, token);
        var result = await ReadResultAsync(process, stdout, 1, token);
        await WriteAsync(process, new { method = "initialized", @params = (object?)null }, token);
        return result;
    }

    // Older servers may silently ignore currentAccountOnly. Only the first product token
    // identifies the server, and an unnamed client can produce "/version" here.
    private static bool SupportsAccountFilter(JsonElement handshake)
    {
        if (handshake.ValueKind != JsonValueKind.Object ||
            !handshake.TryGetProperty("userAgent", out var agent) || agent.ValueKind != JsonValueKind.String) return false;
        var product = agent.GetString().AsSpan().TrimStart();
        var end = product.IndexOfAny(" \t\r\n");
        if (end >= 0) product = product[..end];
        var slash = product.IndexOf('/');
        return slash >= 0 && product.Length <= 128 &&
            SemanticVersion.TryParse(product[(slash + 1)..].ToString(), out var version) &&
            SemanticVersion.TryParse("0.167.0-alpha.4.1", out var minimum) && version.CompareTo(minimum) >= 0;
    }

    private static async Task StopAsync(IAppServerProcess process, CancellationTokenSource stderrCancellation, Task<string>? stderrTask)
    {
        TryStop(process);
        using var exitTimeout = new CancellationTokenSource(ExitWaitTimeout);
        try
        {
            await process.WaitForExitAsync(exitTimeout.Token);
        }
        catch
        {
            // 终止后的短等待不能拖住应用退出。
        }

        stderrCancellation.Cancel();
        if (stderrTask is not null)
        {
            try
            {
                _ = await stderrTask.WaitAsync(StderrWaitTimeout);
            }
            catch
            {
                // stderr 读取超时后放弃，缓冲区始终有大小上限。
            }
        }

        process.Dispose();
    }

    // This separate, opt-in operation never enters the snapshot, cache, or diagnostic paths.
    public async Task<SessionNameLookup> ReadThreadNamesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var names = new Dictionary<string, string>();
        var hasThreads = false;
        var status = NameReadStatus.Complete;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_requestTimeout);
        using var stderrCancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        IAppServerProcess? process = null;
        Task<string>? stderr = null;
        try
        {
            if (_locator.LocateForThreadNames() is not { } executable) return SessionNameLookup.Unavailable;
            deadline.Token.ThrowIfCancellationRequested();
            process = _processFactory.Start(executable);
            stderr = ReadBoundedTextAsync(process.StandardError, 0, stderrCancellation.Token);
            var stdout = new BoundedTextLineReader(process.StandardOutput, MaxStdoutFrameChars);
            var handshake = await InitializeAsync(process, stdout, deadline.Token);
            if (!SupportsAccountFilter(handshake))
                return new(names, NameReadStatus.UpdateRequired);
            var requestId = 1;
            var basicParameters = false;
            async Task<JsonElement> ListAsync(bool archived, string? cursor)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var parameters = new Dictionary<string, object?>
                {
                    ["limit"] = 50, ["archived"] = archived, ["cursor"] = cursor,
                    ["useStateDbOnly"] = true, ["currentAccountOnly"] = true,
                    ["sourceKinds"] = new[] { "cli", "vscode", "appServer", "exec", "subAgent" }
                };
                if (!basicParameters)
                {
                    parameters["sortKey"] = "updated_at";
                    parameters["modelProviders"] = Array.Empty<string>();
                    parameters["sourceKinds"] = new[] { "cli", "vscode", "exec", "appServer", "subAgent",
                        "subAgentReview", "subAgentCompact", "subAgentThreadSpawn", "subAgentOther", "unknown" };
                }
                await WriteAsync(process, new { id = ++requestId, method = "thread/list", @params = parameters }, deadline.Token);
                return await ReadResultAsync(process, stdout, requestId, deadline.Token);
            }

            foreach (var archived in new[] { false, true })
            {
                try
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    string? cursor = null;
                    for (var page = 1; page <= MaxThreadPages; page++)
                    {
                        JsonElement result;
                        try
                        {
                            result = await ListAsync(archived, cursor);
                        }
                        catch (InvalidParametersException) when (!basicParameters && cursor is null)
                        {
                            // Never reuse a cursor under a different sort order or remove privacy filters.
                            basicParameters = true;
                            result = await ListAsync(archived, null);
                        }
                        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("data", out var data) ||
                            data.ValueKind != JsonValueKind.Array) throw new JsonException();
                        hasThreads |= data.GetArrayLength() != 0;
                        foreach (var thread in data.EnumerateArray()) AddThreadName(thread, names);
                        if (!result.TryGetProperty("nextCursor", out var next) || string.IsNullOrEmpty(cursor = next.GetString())) break;
                        if (page == MaxThreadPages || !seen.Add(cursor))
                        {
                            if (status == NameReadStatus.Complete) status = NameReadStatus.Truncated;
                            break;
                        }
                    }
                }
                catch (Exception error) when (error is InvalidOperationException or JsonException &&
                    !deadline.IsCancellationRequested && !process.HasExited)
                {
                    // A bad list response does not invalidate the other index or the already read names.
                    status = NameReadStatus.Failed;
                }
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            status = deadline.IsCancellationRequested || error is TimeoutException
                ? NameReadStatus.TimedOut : NameReadStatus.Failed;
        }
        finally
        {
            if (process is not null) await StopAsync(process, stderrCancellation, stderr);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (names.Count == 0 && status == NameReadStatus.Complete)
            status = hasThreads ? NameReadStatus.NoTitles : NameReadStatus.NoVisibleThreads;
        return new(names, status);
    }

    private static void AddThreadName(JsonElement thread, Dictionary<string, string> names)
    {
        if (thread.ValueKind != JsonValueKind.Object ||
            !thread.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
            !thread.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) return;
        try
        {
            if (RolloutParser.SessionHash(id.GetString()) is not { } hash) return;
            var title = name.GetString()!.Trim().ReplaceLineEndings(" ");
            if (title.Length > 0) names.TryAdd(hash, title);
        }
        catch (InvalidOperationException)
        {
            // A malformed Unicode escape affects this row only.
        }
    }

    private sealed class InvalidParametersException(string message) : InvalidOperationException(message);

    public async Task<AppServerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = DateTimeOffset.UtcNow;
        var executable = _locator.Locate();
        if (executable is null)
        {
            return new AppServerSnapshot(null, null, null, capturedAt, "未找到可信且可启动的 codex.exe")
            {
                ProcessFailure = true
            };
        }

        IAppServerProcess? process = null;
        Task<string>? stderrTask = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_snapshotTimeout);
        using var stderrCancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var errors = new List<string>();
        AccountSnapshot? account = null;
        QuotaSnapshot? quota = null;
        OfficialUsageSnapshot? usage = null;
        var accountComplete = false;
        var generalFiveHourQuotaComplete = false;
        var generalWeeklyQuotaComplete = false;
        var resetCountComplete = false;
        var resetDetailsComplete = false;
        var usageSummaryComplete = false;
        var hasDailyUsageResponse = false;
        var dailyUsageComplete = false;
        var hasInvalidDailyRows = false;
        var successfulMethodCount = 0;
        var initialized = false;

        try
        {
            process = _processFactory.Start(executable);
            stderrTask = ReadBoundedTextAsync(process.StandardError, MaxStderrChars, stderrCancellation.Token);
            var stdout = new BoundedTextLineReader(process.StandardOutput, MaxStdoutFrameChars);

            await InitializeAsync(process, stdout, deadline.Token);
            initialized = true;

            try
            {
                await WriteAsync(process, new { id = 2, method = "account/read", @params = new { refreshToken = false } }, deadline.Token);
                account = AppServerResponseParser.ParseAccount(await ReadResultAsync(process, stdout, 2, deadline.Token));
                accountComplete = account is not null;
                successfulMethodCount++;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                errors.Add($"账户：{SanitizeError(exception.Message)}");
            }

            try
            {
                await WriteAsync(process, new { id = 3, method = "account/rateLimits/read" }, deadline.Token);
                var quotaResult = AppServerResponseParser.ParseQuotaDetailed(
                    await ReadResultAsync(process, stdout, 3, deadline.Token));
                quota = quotaResult.Snapshot;
                generalFiveHourQuotaComplete = quotaResult.GeneralFiveHourComplete;
                generalWeeklyQuotaComplete = quotaResult.GeneralWeeklyComplete;
                resetCountComplete = quotaResult.ResetCreditCountComplete;
                resetDetailsComplete = quotaResult.ResetCreditDetailsComplete;
                successfulMethodCount++;
                for (var attempt = 1;
                     attempt < MaxResetDetailsAttempts && NeedsResetDetailsRetry(quota);
                     attempt++)
                {
                    await Task.Delay(ResetDetailsRetryDelay, deadline.Token);
                    var requestId = 30 + attempt;
                    await WriteAsync(process, new { id = requestId, method = "account/rateLimits/read" }, deadline.Token);
                    var retryResult = AppServerResponseParser.ParseQuotaDetailed(
                        await ReadResultAsync(process, stdout, requestId, deadline.Token));
                    successfulMethodCount++;
                    var retry = retryResult.Snapshot;
                    if (retryResult.ResetCreditDetailsComplete && retry is not null)
                    {
                        quota = quota! with
                        {
                            ResetCreditCount = retry.ResetCreditCount ?? quota!.ResetCreditCount,
                            ResetCreditDetailsComplete = true,
                            ResetCredits = retry.ResetCredits
                        };
                        resetCountComplete = retryResult.ResetCreditCountComplete;
                        resetDetailsComplete = true;
                    }
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                errors.Add($"额度：{SanitizeError(exception.Message)}");
            }

            try
            {
                await WriteAsync(process, new { id = 4, method = "account/usage/read" }, deadline.Token);
                var usageResult = AppServerResponseParser.ParseOfficialUsageDetailed(
                    await ReadResultAsync(process, stdout, 4, deadline.Token));
                usage = usageResult.Snapshot;
                usageSummaryComplete = usageResult.SummaryComplete;
                hasDailyUsageResponse = usageResult.DailyUsageRecognized;
                dailyUsageComplete = usageResult.DailyUsageComplete;
                hasInvalidDailyRows = usageResult.HasInvalidDailyRows;
                successfulMethodCount++;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                errors.Add($"趋势：{SanitizeError(exception.Message)}");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            errors.Add("整体读取超过截止时间");
        }
        catch (Exception exception)
        {
            errors.Add($"Codex app-server：{SanitizeError(exception.Message)}");
        }
        finally
        {
            if (process is not null)
            {
                await StopAsync(process, stderrCancellation, stderrTask);
            }
        }

        return new AppServerSnapshot(
            account,
            quota,
            usage,
            capturedAt,
            errors.Count == 0 ? null : string.Join("；", errors))
        {
            Completeness = new AppServerCompleteness(
                accountComplete,
                generalFiveHourQuotaComplete,
                generalWeeklyQuotaComplete,
                false,
                resetCountComplete,
                resetDetailsComplete,
                usageSummaryComplete,
                dailyUsageComplete),
            HasDailyUsageResponse = hasDailyUsageResponse,
            HasInvalidDailyRows = hasInvalidDailyRows,
            SuccessfulMethodCount = successfulMethodCount,
            ProcessFailure = !initialized
        };
    }

    private static bool NeedsResetDetailsRetry(QuotaSnapshot? quota)
        => quota?.ResetCreditCount is > 0 && !quota.ResetCreditDetailsComplete;

    private async Task<JsonElement> ReadResultAsync(
        IAppServerProcess process,
        BoundedTextLineReader reader,
        int expectedId,
        CancellationToken operationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(operationToken);
        request.CancelAfter(_requestTimeout);
        try
        {
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(request.Token);
                }
                catch (InvalidDataException)
                {
                    TryStop(process);
                    throw;
                }

                if (line is null)
                {
                    throw new InvalidOperationException("app-server 已退出");
                }

                using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 64 });
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) ||
                    id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var idValue) || idValue != expectedId)
                {
                    continue;
                }

                if (root.TryGetProperty("error", out var error))
                {
                    var message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var text) &&
                        text.ValueKind == JsonValueKind.String ? text.GetString()! : "app-server 请求失败";
                    if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var code) &&
                        code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var value) && value == -32602)
                        throw new InvalidParametersException(message);
                    throw new InvalidOperationException(message);
                }

                if (!root.TryGetProperty("result", out var result))
                {
                    throw new InvalidOperationException("app-server 响应缺少 result");
                }

                return result.Clone();
            }
        }
        catch (OperationCanceledException) when (!operationToken.IsCancellationRequested)
        {
            throw new TimeoutException("app-server 单项请求超时");
        }
    }

    private static async Task WriteAsync(IAppServerProcess process, object message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message);
        await process.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken);
        await process.StandardInput.FlushAsync(cancellationToken);
    }

    private static async Task<string> ReadBoundedTextAsync(TextReader reader, int maxChars, CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        var result = new StringBuilder(Math.Min(maxChars, 4096));
        while (true)
        {
            var read = await reader.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return result.ToString();
            }

            var remaining = maxChars - result.Length;
            if (remaining > 0)
            {
                result.Append(buffer, 0, Math.Min(read, remaining));
            }
        }
    }

    private static void TryStop(IAppServerProcess process)
    {
        try
        {
            process.StandardInput.Close();
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch
        {
            // 进程已经退出时无需处理。
        }
    }

    private static string SanitizeError(string message)
    {
        var sanitized = message.Replace('\r', ' ').Replace('\n', ' ');
        sanitized = SensitiveValuePattern.Replace(sanitized, "[credential]");
        sanitized = PrivatePathPattern.Replace(sanitized, "[path]");
        return sanitized.Length <= 512 ? sanitized : sanitized[..512] + "…";
    }

    internal static string ClientVersion
        => typeof(CodexAppServerClient).Assembly
               .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
               .InformationalVersion?
               .Split('+', 2)[0]
           ?? "0.1.0";

    private sealed class BoundedTextLineReader(TextReader reader, int maxChars)
    {
        private readonly char[] _buffer = new char[4096];
        private readonly StringBuilder _line = new(Math.Min(maxChars, 4096));
        private int _position;
        private int _length;

        public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            _line.Clear();
            while (true)
            {
                if (_position >= _length)
                {
                    _length = await reader.ReadAsync(_buffer, cancellationToken);
                    _position = 0;
                    if (_length == 0)
                    {
                        return _line.Length == 0 ? null : _line.ToString();
                    }
                }

                var value = _buffer[_position++];
                if (value == '\n')
                {
                    if (_line.Length > 0 && _line[^1] == '\r')
                    {
                        _line.Length--;
                    }

                    return _line.ToString();
                }

                if (_line.Length >= maxChars)
                {
                    throw new InvalidDataException($"app-server stdout JSON 帧超过 {maxChars} 字符上限");
                }

                _line.Append(value);
            }
        }
    }
}
