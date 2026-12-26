using System.Collections.ObjectModel;
using System.Windows.Input;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.ViewModels;

internal static class RequestPaging
{
    // Replay only previously opened pages. Each chain starts with its own fresh cursor and first-page totals.
    internal static async Task<(RequestPage Page, int Loaded, bool Retry)> ReadAsync(
        Func<RequestCursor?, Task<RequestPage>> query, RequestCursor? cursor, int maxPages, CancellationToken token)
    {
        var first = await query(cursor);
        token.ThrowIfCancellationRequested();
        if (first.Rows.Count == 0 || cursor is not null && first.NextCursor == cursor)
            return (first with { Rows = [], NextCursor = null }, 0, false);
        if (maxPages <= 1 || first.NextCursor is null) return (first, 1, false);

        var rows = first.Rows.ToList();
        var next = first.NextCursor;
        var seen = new HashSet<RequestCursor> { next };
        var loaded = 1;
        var retry = false;
        while (loaded < maxPages && next is not null)
        {
            RequestPage part;
            try { part = await query(next); }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                // Keep the successfully refreshed prefix. Retry must start at this new cursor.
                retry = true;
                break;
            }
            token.ThrowIfCancellationRequested();
            if (part.Rows.Count == 0 || part.NextCursor is not null && !seen.Add(part.NextCursor))
            {
                next = null;
                break;
            }
            rows.AddRange(part.Rows);
            next = part.NextCursor;
            loaded++;
        }
        return (first with { Rows = rows, NextCursor = next }, loaded, retry);
    }
}

public sealed class RequestSessionViewModel : ObservableObject
{
    private const int Batch = 24;
    private readonly RequestGroup _session;
    private readonly bool _english;
    private readonly bool _ascending;
    private readonly Action<RequestTurnViewModel> _load;
    private RequestGroup[]? _ordered;
    private string? _title;
    private bool _open;

    internal RequestSessionViewModel(RequestGroup session, bool english, bool ascending,
        Action<RequestTurnViewModel> load, decimal allTokens)
    {
        _session = session;
        _english = english;
        _ascending = ascending;
        _load = load;
        MoreTurns = new RelayCommand(AppendTurns);
        if (allTokens > 0)
        {
            TokenShare = (double)(100m * session.TotalTokens / allTokens);
            TokenShareText = TokenShare switch
            {
                > 0 and < 0.1 => "<0.1%",
                > 99.9 and < 100 => ">99.9%",
                _ => $"{TokenShare:0.#}%"
            };
        }
    }

    internal static IOrderedEnumerable<RequestGroup> Order(IEnumerable<RequestGroup> groups, bool ascending, string? sort = null) =>
        (sort switch
        {
            "tokens" => groups.OrderByDescending(g => g.TotalTokens).ThenByDescending(g => g.Last),
            "cost" => groups.OrderByDescending(g => g.Totals.Cost).ThenByDescending(g => g.Last),
            _ => ascending ? groups.OrderBy(g => g.First) : groups.OrderByDescending(g => g.Last)
        }).ThenBy(group => group.Key, StringComparer.Ordinal);

    public string Code => _session.Key;
    public double TokenShare { get; }
    public string TokenShareText { get; } = "—";
    public string? Title => _title;
    public string Name => Code == "" ? (_english ? "Unlinked records" : "未关联记录")
        : _title is null ? Code : $"{Code} · {_title}";
    public string Heading => Title ?? Name;
    internal void SetTitle(string? title)
    {
        if (_title == title) return;
        _title = title;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Heading));
    }

    public string LastActivity => _session.Last.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
    public string TurnCount
    {
        get
        {
            var turns = _session.Children.Count(group => group.Key != "");
            return _english ? $"{turns} {(turns == 1 ? "turn" : "turns")}" : $"{turns} 轮问答";
        }
    }
    public string RecordCount => _english
        ? $"{_session.Totals.Count:N0} {(_session.Totals.Count == 1 ? "record" : "records")}"
        : $"{_session.Totals.Count:N0} 条记录";
    public string TokenCount => $"{_session.TotalTokens:N0} {(_english ? "tokens" : "Token")}";
    public string Summary => $"{LastActivity}   ·   {TurnCount}   ·   {RecordCount}   ·   {TokenCount}";

    public string Cost => RequestRowViewModel.FormatGroupCost(_session.Totals);
    public bool Expanded
    {
        get => _open;
        set { if (SetProperty(ref _open, value) && value && Turns.Count == 0) AppendTurns(); }
    }
    public ObservableCollection<RequestTurnViewModel> Turns { get; } = [];
    public bool HasMore => Turns.Count < _session.Children.Count;
    public ICommand MoreTurns { get; }

    internal void RestoreExpansion(RequestSessionViewModel previous)
    {
        var open = previous.Turns.Where(t => t.Expanded).ToDictionary(t => t.Key, t => t.LoadedPages);
        Expanded = true;
        // The summaries are already in memory. Only an expanded, still matching turn reads its requests.
        var lastOpen = open.Count == 0 ? -1 : Array.FindLastIndex(_ordered!, g => open.ContainsKey(g.Key));
        while (HasMore && (Turns.Count < previous.Turns.Count || Turns.Count <= lastOpen)) AppendTurns();
        foreach (var turn in Turns)
        {
            if (!open.TryGetValue(turn.Key, out var pages)) continue;
            turn.LoadedPages = pages;
            turn.Expanded = true;
        }
    }

    private void AppendTurns()
    {
        _ordered ??= Order(_session.Children, _ascending).ToArray();
        var limit = Math.Min(_ordered.Length, Turns.Count + Batch);
        while (Turns.Count < limit) Turns.Add(new(Code, _ordered[Turns.Count], _english, _load));
        OnPropertyChanged(nameof(HasMore));
    }
}

public sealed class RequestTurnViewModel : ObservableObject
{
    private readonly bool _english;
    private readonly Action<RequestTurnViewModel> _load;
    private bool _open, _busy, _failed;
    private readonly RequestGroup _turn;

    internal RequestTurnViewModel(string session, RequestGroup turn, bool english, Action<RequestTurnViewModel> load)
    {
        Session = session;
        _turn = turn;
        _english = english;
        _load = load;
        More = new RelayCommand(() => _load(this));
    }

    internal string Session { get; }
    internal string Key => _turn.Key;
    internal RequestCursor? Cursor { get; private set; }
    internal int LoadedPages { get; set; }
    public ObservableCollection<RequestRowViewModel> Requests { get; } = [];
    public bool Expanded
    {
        get => _open;
        set { if (SetProperty(ref _open, value) && value && Requests.Count == 0) _load(this); }
    }
    public string Label => Key.Length == 0 ? (_english ? "No turn ID" : "未归组")
        : _turn.First.ToLocalTime().ToString("MM/dd HH:mm:ss");
    public string Count => Key.Length == 0
        ? (_english ? $"{_turn.Totals.Count:N0} records" : $"{_turn.Totals.Count:N0} 条记录")
        : (_english ? $"{_turn.Totals.Count:N0} {(_turn.Totals.Count == 1 ? "call" : "calls")}" : $"{_turn.Totals.Count:N0} 次请求");
    public string Model => _turn.Model switch
    {
        null => _english ? "Mixed models" : "多模型",
        "unknown" => _english ? "Unknown" : "未知模型",
        var model => model
    };
    public string Output => _turn.Totals.Output is { } value
        ? (_turn.Totals.KnownOutputCount < _turn.Totals.Count ? "≥ " : "") + value.ToString("N0") : "—";
    public string Total => _turn.TotalTokens.ToString("N0");
    public string Duration => RequestRowViewModel.Seconds(_turn.Timing?.DurationSeconds);
    public string First => RequestRowViewModel.Seconds(_turn.Timing?.FirstModelTokenSeconds);
    public string Speed => RequestRowViewModel.FormatSpeed(_turn.Timing?.DurationSeconds is > 0
        ? _turn.Timing.OutputTokens / _turn.Timing.DurationSeconds : null);
    public string Cost => RequestRowViewModel.FormatGroupCost(_turn.Totals);
    public string Explanation => Key.Length == 0
        ? (_english ? "No reliable turn link. These records may belong to different turns." : "缺少可靠的轮次关联，这些记录可能来自不同问答。")
        : _turn.Timing?.DurationSeconds is null
            ? (_english ? "Incomplete turn or filtered requests. Timing unavailable." : "整轮计时不完整，或筛选只覆盖部分请求。")
            : _turn.Timing.FirstModelTokenSeconds is null
                ? (_english ? "First token time unavailable." : "缺少首个模型 Token 的有效时间。") : "";

    public bool HasExplanation => Explanation.Length > 0;
    public bool Busy { get => _busy; private set => SetProperty(ref _busy, value); }
    public bool HasMore => !Busy && (_failed || Cursor is not null);
    public string MoreLabel => _failed ? (_english ? "Retry" : "读取失败，重试") : (_english ? "Load more" : "加载更多");
    public ICommand More { get; }

    internal async Task ReadAsync(Func<RequestCursor?, Task<RequestPage>> query, CancellationToken token)
    {
        if (Busy || token.IsCancellationRequested) return;
        Busy = true;
        OnPropertyChanged(nameof(HasMore));
        try
        {
            var (page, loaded, retry) = await RequestPaging.ReadAsync(query, Cursor, Cursor is null ? LoadedPages : 1, token);
            token.ThrowIfCancellationRequested();
            foreach (var row in page.Rows) Requests.Add(new RequestRowViewModel(row, _english));
            LoadedPages = Cursor is null ? loaded : LoadedPages + loaded;
            Cursor = page.NextCursor;
            _failed = retry || Requests.Count == 0;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { _failed = true; }
        finally
        {
            Busy = false;
            OnPropertyChanged(nameof(HasMore));
            OnPropertyChanged(nameof(MoreLabel));
        }
    }
}
