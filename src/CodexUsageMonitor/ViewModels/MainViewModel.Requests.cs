using System.Collections.ObjectModel;
using System.Windows.Input;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.ViewModels;

public sealed record RequestChoice(string? Key, string Label);

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _titleRead;
    private IReadOnlyDictionary<string, string>? _names;
    private bool _showRequestNames, _ascending;
    private RequestFilter? _optionScope;
    private RequestTotals? _totals;
    private RelayCommand? _sort, _resetFilters;
    public string TotalRequests => _totals?.Count.ToString("N0") ?? "—";
    public string TotalOutput => _totals?.Output?.ToString("N0") ?? "—";
    public string OutputCoverage => _totals is { } values && values.KnownOutputCount < values.Count
        ? $"{values.KnownOutputCount}/{values.Count}" : "";
    public string TotalCacheRate => _totals?.CacheRate is { } value ? $"{value:0.#}%" : "—";
    public double TotalCachePercent => _totals?.CacheRate ?? 0;
    public string TotalRequestCost => _totals?.Cost is { } value ? value is > 0 and < .00005m ? "< $0.0001" : $"${value:0.0000}" : "—";
    public string PriceCoverage => _totals is { Count: > 0 } values ? $"{values.PricedCount}/{values.Count}" : "";
    public bool HasRequestFilters => _requestDateKey is not null || _requestSessionKey is not null || _requestModelKey is not null;
    public string SortText => IsEnglish ? _ascending ? "Oldest first ↑" : "Newest first ↓" : _ascending ? "时间升序 ↑" : "时间降序 ↓";
    public ICommand SortRequestsCommand => _sort ??= new(() =>
    {
        _ascending = !_ascending;
        OnPropertyChanged(nameof(SortText));
        StartRequestRead();
    });
    public ICommand ResetRequestFiltersCommand => _resetFilters ??= new(() => OpenRequestsFor(null, null));
    private bool _nameConfirmationPending;
    public bool IsNameConfirmationPending
    {
        get => _nameConfirmationPending;
        private set => SetProperty(ref _nameConfirmationPending, value);
    }

    public bool ShowRequestNames
    {
        get => _showRequestNames;
        private set => SetProperty(ref _showRequestNames, value);
    }

    public void ToggleRequestNames()
    {
        if (ShowRequestNames || IsNameConfirmationPending) DismissRequestNames();
        else if (IsRequestsVisible && !_shutdownStarted) IsNameConfirmationPending = true;
    }

    public void ConfirmRequestNames()
    {
        if (!IsNameConfirmationPending || !IsRequestsVisible || _shutdownStarted) return;
        IsNameConfirmationPending = false;
        ShowRequestNames = true;
        _titleRead = new CancellationTokenSource();
        TrackRead(LoadNamesAsync(_titleRead));
    }

    public void DismissRequestNames()
    {
        IsNameConfirmationPending = false;
        if (!ShowRequestNames) return;
        ShowRequestNames = false;
        var previous = _titleRead;
        _titleRead = null;
        previous?.Cancel();
        _names = null;
        RefreshSessionLabels();
    }

    private async Task LoadNamesAsync(CancellationTokenSource source)
    {
        try
        {
            var names = await _dashboardService.ReadSessionNamesAsync(source.Token);
            source.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_titleRead, source) || !IsRequestsVisible || !ShowRequestNames) return;
            _names = names;
            RefreshSessionLabels();
        }
        catch (Exception)
        {
            if (ReferenceEquals(_titleRead, source)) DismissRequestNames();
        }
        finally
        {
            if (ReferenceEquals(_titleRead, source)) _titleRead = null;
            source.Dispose();
        }
    }

    private void RefreshSessionLabels()
    {
        RebuildRequestChoices();
        RequestRows.Clear();
        foreach (var item in _requestValues) RequestRows.Add(ToRequestRow(item));
    }

    private RequestRowViewModel ToRequestRow(RequestUsageRow item) => new(item, IsEnglish,
        item.Usage.SessionCode is { } code ? _names?.GetValueOrDefault(code) : null);

    private void UpdateTotals(RequestTotals? totals)
    {
        _totals = totals;
        OnPropertyChanged(nameof(TotalRequests));
        OnPropertyChanged(nameof(TotalOutput));
        OnPropertyChanged(nameof(OutputCoverage));
        OnPropertyChanged(nameof(TotalCacheRate));
        OnPropertyChanged(nameof(TotalCachePercent));
        OnPropertyChanged(nameof(TotalRequestCost));
        OnPropertyChanged(nameof(PriceCoverage));
    }

    private readonly List<RequestUsageRow> _requestValues = [];
    private RequestFilterOptions _requestOptions = new([], [], false);
    private RequestCursor? _requestNext;
    private CancellationTokenSource? _requestRead;
    private Task? _requestOperationsTask;
    private DashboardSnapshot? _requestSnapshot;
    private DateOnly? _linkStart, _linkEnd, _analysisStart, _analysisEnd;
    private UsageAggregation? _analysisMetrics;
    private DateTime? _requestDay;
    private string? _requestDateKey, _requestSessionKey, _requestModelKey;
    private bool _requestChoicesUpdating, _requestLoaded, _requestOptionsFresh;
    private string _requestStatus = string.Empty;
    private RelayCommand? _openAnalysisRequests, _moreRequests, _retryRequests;

    public ObservableCollection<RequestRowViewModel> RequestRows { get; } = [];
    public IReadOnlyList<RequestChoice> RequestDates { get; private set; } = [];
    public IReadOnlyList<RequestChoice> RequestSessions { get; private set; } = [];
    public IReadOnlyList<RequestChoice> RequestModels { get; private set; } = [];
    public string RequestStatus { get => _requestStatus; private set => SetProperty(ref _requestStatus, value); }
    public bool HasMoreRequests => _requestNext is not null;
    public bool IsRequestDateCustom => _requestDateKey == "day";
    public bool CanRetryRequests { get; private set; }
    public ICommand MoreRequestsCommand => _moreRequests ??= new(() => StartRequestRead(append: true));
    public ICommand RetryRequestsCommand => _retryRequests ??= new(() => StartRequestRead(append: _requestNext is not null));
    public ICommand OpenAnalysisRequestsCommand => _openAnalysisRequests ??= new(
        () => OpenRequestsFor(_analysisStart, _analysisEnd), () => _analysisStart.HasValue && _analysisEnd.HasValue);
    public string AnalysisTurnSpeedText => RequestRowViewModel.FormatSpeed(_analysisMetrics?.WeightedTurnOutputTokensPerSecond);
    public string AnalysisSpeedLabel => IsEnglish ? "Turn output speed" : "整轮输出均速";
    public string AnalysisSpeedHelp => IsEnglish ? "Measured turns’ total output divided by their combined duration, including reasoning and tool waits."
        : "可测轮次的总输出 Token 除以这些轮次的总耗时，包含推理和工具等待。";
    public string AnalysisTimingHelp => AnalysisSpeedHelp + Environment.NewLine + AnalysisMeasuredCountText;
    public string AnalysisMeasuredCountText => _analysisMetrics is not { ConfirmedTurnCount: > 0 } metrics ? "—" : IsEnglish
        ? $"{metrics.MeasuredTurnCount}/{metrics.ConfirmedTurnCount} turns measured"
        : $"已测 {metrics.MeasuredTurnCount}/{metrics.ConfirmedTurnCount} 轮";

    public RequestChoice? SelectedRequestDate
    {
        get => RequestDates.FirstOrDefault(c => c.Key == _requestDateKey);
        set
        {
            if (!SetRequestChoice(ref _requestDateKey, value)) return;
            if (IsRequestDateCustom) _requestDay ??= RequestToday.ToDateTime(TimeOnly.MinValue);
            OnPropertyChanged(nameof(RequestDay));
            OnPropertyChanged(nameof(IsRequestDateCustom));
            StartRequestRead();
        }
    }

    public RequestChoice? SelectedRequestSession
    {
        get => RequestSessions.FirstOrDefault(c => c.Key == _requestSessionKey);
        set { if (SetRequestChoice(ref _requestSessionKey, value)) StartRequestRead(); }
    }

    public RequestChoice? SelectedRequestModel
    {
        get => RequestModels.FirstOrDefault(c => c.Key == _requestModelKey);
        set { if (SetRequestChoice(ref _requestModelKey, value)) StartRequestRead(); }
    }

    public DateTime? RequestDay
    {
        get => _requestDay;
        set { if (SetProperty(ref _requestDay, value?.Date) && IsRequestDateCustom) StartRequestRead(); }
    }

    private DateOnly RequestToday => DateOnly.FromDateTime(_lastSnapshot?.RefreshedAt.LocalDateTime ?? DateTime.Today);

    private bool SetRequestChoice(ref string? field, RequestChoice? choice)
    {
        if (_requestChoicesUpdating || choice is null || choice.Key == field) return false;
        field = choice.Key;
        return true;
    }

    private void RebuildRequestChoices()
    {
        _requestChoicesUpdating = true;
        try
        {
            List<RequestChoice> dates = [
                new(null, IsEnglish ? "All dates" : "全部日期"),
                new("today", IsEnglish ? "Today" : "今天"),
                new("week", IsEnglish ? "Last 7 days" : "最近 7 天"),
                new("month", IsEnglish ? "Last 30 days" : "最近 30 天"),
                new("day", IsEnglish ? "Choose date" : "指定日期")
            ];
            if (_linkStart is { } start && _linkEnd is { } end)
                dates.Add(new("range", start == end ? $"{start:yyyy/MM/dd}" : $"{start:yyyy/MM/dd} – {end:yyyy/MM/dd}"));
            RequestDates = dates;
            List<RequestChoice> sessions = [new(null, IsEnglish ? "All sessions" : "全部会话")];
            if (_requestOptions.HasUnlinked || _requestSessionKey == string.Empty)
                sessions.Add(new(string.Empty, IsEnglish ? "Unlinked" : "未关联"));
            sessions.AddRange(_requestOptions.SessionCodes.Select(code => new RequestChoice(code, _names?.GetValueOrDefault(code) is { } name ? $"{code} · {name}" : code)));
            if (!string.IsNullOrEmpty(_requestSessionKey) && sessions.All(c => c.Key != _requestSessionKey))
                sessions.Add(new(_requestSessionKey, _requestSessionKey));
            RequestSessions = sessions;
            var models = _requestOptions.Models.AsEnumerable();
            if (_requestModelKey is not null) models = models.Append(_requestModelKey);
            RequestModels = [new(null, IsEnglish ? "All models" : "全部模型"), .. models.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(model => new RequestChoice(model, model == "unknown" ? (IsEnglish ? "Unknown model" : "未知模型") : model))];
            OnPropertyChanged(nameof(RequestDates));
            OnPropertyChanged(nameof(RequestSessions));
            OnPropertyChanged(nameof(RequestModels));
            OnPropertyChanged(nameof(SelectedRequestDate));
            OnPropertyChanged(nameof(SelectedRequestSession));
            OnPropertyChanged(nameof(SelectedRequestModel));
            OnPropertyChanged(nameof(IsRequestDateCustom));
        }
        finally { _requestChoicesUpdating = false; }
    }

    private RequestFilter CurrentRequestFilter()
    {
        var today = RequestToday;
        DateOnly? day = _requestDay is { } date ? DateOnly.FromDateTime(date) : null;
        (DateOnly? start, DateOnly? end) = _requestDateKey switch
        {
            "day" => (day, day),
            "range" => (_linkStart, _linkEnd),
            "today" => (today, today),
            "week" => (today.AddDays(-6), today),
            "month" => (today.AddDays(-29), today),
            _ => ((DateOnly?)null, null)
        };
        return new(start, end, _requestSessionKey, _requestModelKey) { Ascending = _ascending };
    }

    public void OpenRequestsFor(DateOnly? start, DateOnly? end, string? model = null)
    {
        (_linkStart, _linkEnd) = (start, end);
        _requestDateKey = start.HasValue && end.HasValue ? "range" : null;
        _requestModelKey = model;
        _requestSessionKey = null;
        RebuildRequestChoices();
        _requestLoaded = false;
        CancelRequestOperations();
        if (CurrentPage == "requests") StartRequestRead();
        else CurrentPage = "requests";
    }

    private void SetRequestAnalysisRange(DateOnly? start, DateOnly? end)
    {
        (_analysisStart, _analysisEnd) = (start, end);
        _openAnalysisRequests?.RaiseCanExecuteChanged();
    }

    private void SetRequestAnalysisMetrics(UsageAggregation? usage)
    {
        _analysisMetrics = usage;
        OnPropertyChanged(nameof(AnalysisTurnSpeedText));
        OnPropertyChanged(nameof(AnalysisMeasuredCountText));
        OnPropertyChanged(nameof(AnalysisTimingHelp));
    }

    private void EnsureRequestsLoaded()
    {
        if (RequestDates.Count == 0) RebuildRequestChoices();
        if (!_requestLoaded && (_requestRead is null || _requestRead.IsCancellationRequested)) StartRequestRead();
    }

    private void OnRequestSnapshotApplied(DashboardSnapshot snapshot)
    {
        if (ReferenceEquals(_requestSnapshot, snapshot)) return;
        // Snapshots contain plan type, not a stable account ID. Do not carry consent across refreshes.
        DismissRequestNames();
        _requestSnapshot = snapshot;
        _requestLoaded = false;
        _requestOptionsFresh = false;
        if (CurrentPage == "requests") StartRequestRead();
        else CancelRequestOperations();
    }

    private void OnRequestLanguageChanged()
    {
        RefreshSessionLabels();
        OnPropertyChanged(nameof(SortText));
        SetRequestAnalysisMetrics(_analysisMetrics);
        OnPropertyChanged(nameof(AnalysisSpeedLabel));
        OnPropertyChanged(nameof(AnalysisSpeedHelp));
        UpdateRequestStatus();
    }

    private Task? RequestOperationsTask => _requestOperationsTask;
    private void CancelRequestOperations() => _requestRead?.Cancel();

    private void StartRequestRead(bool append = false)
    {
        if (_shutdownStarted || append && (_requestNext is null || _requestRead is not null)) return;
        CancelRequestOperations();
        if (!append)
        {
            OnPropertyChanged(nameof(HasRequestFilters));
            UpdateTotals(null);
            _requestNext = null;
            _requestValues.Clear();
            RequestRows.Clear();
            _requestLoaded = false;
        }
        CanRetryRequests = false;
        OnPropertyChanged(nameof(CanRetryRequests));
        OnPropertyChanged(nameof(HasMoreRequests));
        if (IsRequestDateCustom && !_requestDay.HasValue)
        {
            RequestStatus = IsEnglish ? "Choose a date." : "请选择日期。";
            return;
        }
        var source = new CancellationTokenSource();
        _requestRead = source;
        UpdateRequestStatus();
        TrackRead(ReadRequestsAsync(CurrentRequestFilter(), _requestNext, source));
    }

    private void TrackRead(Task read)
    {
        // Keep canceled, winding-down reads in the shutdown wait without delaying the new filter.
        _requestOperationsTask = _requestOperationsTask is { IsCompleted: false } previous
            ? Task.WhenAll(previous, read) : read;
    }

    private async Task ReadRequestsAsync(RequestFilter filter, RequestCursor? cursor, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            var scope = filter with { SessionCode = null, Ascending = false };
            if (!_requestOptionsFresh || _optionScope != scope)
            {
                var options = await _dashboardService.GetRequestFilterOptionsAsync(scope, token);
                token.ThrowIfCancellationRequested();
                if (filter.SessionCode is { } session && (session == "" ? !options.HasUnlinked : !options.SessionCodes.Contains(session)))
                {
                    _requestSessionKey = null;
                    filter = filter with { SessionCode = null };
                    OnPropertyChanged(nameof(HasRequestFilters));
                }
                _optionScope = scope;
                _requestOptions = options;
                _requestOptionsFresh = true;
                RebuildRequestChoices();
            }
            var page = await _dashboardService.QueryRequestsAsync(filter, cursor, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            if (cursor is null) UpdateTotals(page.Totals);
            foreach (var item in page.Rows)
            {
                _requestValues.Add(item);
                RequestRows.Add(ToRequestRow(item));
            }
            _requestNext = page.NextCursor;
            _requestLoaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { if (!token.IsCancellationRequested) CanRetryRequests = true; }
        finally
        {
            if (ReferenceEquals(_requestRead, source))
            {
                _requestRead = null;
                OnPropertyChanged(nameof(HasMoreRequests));
                OnPropertyChanged(nameof(CanRetryRequests));
                if (!token.IsCancellationRequested) UpdateRequestStatus();
            }
            source.Dispose();
        }
    }

    private void UpdateRequestStatus()
    {
        RequestStatus = CanRetryRequests ? (IsEnglish ? "Couldn’t read local usage." : "读取本机记录失败。")
            : _requestRead is not null ? (IsEnglish ? "Loading…" : "读取中…")
            : RequestRows.Count != 0 || !_requestLoaded ? string.Empty
            : _requestDateKey is null && _requestSessionKey is null && _requestModelKey is null
                ? (IsEnglish ? "No local usage records." : "暂无本机用量记录。")
                : (IsEnglish ? "No matching records." : "没有匹配的记录。");
    }
}
