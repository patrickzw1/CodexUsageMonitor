using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.Core.Services;

public interface IRolloutUsageScanner
{
    Task<int> RefreshAsync(CancellationToken cancellationToken = default);
}

public interface ICodexAppServerClient
{
    Task<IReadOnlyDictionary<string, string>> ReadThreadNamesAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    Task<AppServerSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default);
}

public interface ICodexExecutableLocator
{
    string? Locate();
}

public interface IAppServerProcess : IDisposable
{
    TextWriter StandardInput { get; }
    TextReader StandardOutput { get; }
    TextReader StandardError { get; }
    bool HasExited { get; }
    void Kill();
    Task WaitForExitAsync(CancellationToken cancellationToken);
}

public interface IAppServerProcessFactory
{
    IAppServerProcess Start(string executable);
}

public interface IPriceCatalogService
{
    Task<PricingSnapshot> RefreshAsync(CancellationToken cancellationToken = default);
}

public interface IUpdateCheckSettingsStore
{
    Task<bool> GetAutoUpdateCheckEnabledAsync(CancellationToken cancellationToken = default);
    Task SetAutoUpdateCheckEnabledAsync(bool value, CancellationToken cancellationToken = default);
    Task<UpdateCheckCache> GetUpdateCheckCacheAsync(CancellationToken cancellationToken = default);
    Task SetUpdateCheckCacheAsync(UpdateCheckCache cache, CancellationToken cancellationToken = default);
}

public interface IUpdateCheckService
{
    Task<bool> GetAutoCheckEnabledAsync(CancellationToken cancellationToken = default);
    Task SetAutoCheckEnabledAsync(bool value, CancellationToken cancellationToken = default);
    Task<UpdateCheckResult> CheckAsync(bool force, CancellationToken cancellationToken = default);
    Task SnoozeAsync(string version, CancellationToken cancellationToken = default);
}

public interface IDashboardService
{
    string DatabasePath { get; }

    Task<DashboardSnapshot> RefreshAsync(
        bool forceAppServer = false,
        CancellationToken cancellationToken = default);

    Task<UsageAggregation> QueryLocalUsageAsync(
        DateOnly startInclusive,
        DateOnly endInclusive,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Historical local ranges are unavailable for this dashboard service.");

    Task<RequestPage> QueryRequestsAsync(
        RequestFilter filter,
        RequestCursor? cursor = null,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Request history is unavailable for this dashboard service.");

    Task<IReadOnlyDictionary<string, string>> ReadSessionNamesAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

    Task<RequestFilterOptions> GetRequestFilterOptionsAsync(RequestFilter filter, CancellationToken cancellationToken)
        => GetRequestFilterOptionsAsync(cancellationToken);

    Task<RequestFilterOptions> GetRequestFilterOptionsAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Request filters are unavailable for this dashboard service.");

    Task<bool> GetNotificationsEnabledAsync(CancellationToken cancellationToken = default);
    Task SetNotificationsEnabledAsync(bool value, CancellationToken cancellationToken = default);
    Task<bool> GetDarkModeEnabledAsync(CancellationToken cancellationToken = default);
    Task SetDarkModeEnabledAsync(bool value, CancellationToken cancellationToken = default);
    Task<bool> GetEnglishEnabledAsync(CancellationToken cancellationToken = default);
    Task SetEnglishEnabledAsync(bool value, CancellationToken cancellationToken = default);
}
