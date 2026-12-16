using System.Collections.ObjectModel;
using System.Windows.Input;
using CodexUsageMonitor.Core.Models;

namespace CodexUsageMonitor.ViewModels;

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
        Action<RequestTurnViewModel> load)
    {
        _session = session;
        _english = english;
        _ascending = ascending;
        _load = load;
        MoreTurns = new RelayCommand(AppendTurns);
    }

    internal static IOrderedEnumerable<RequestGroup> Order(IEnumerable<RequestGroup> groups, bool ascending) =>
        (ascending ? groups.OrderBy(group => group.First) : groups.OrderByDescending(group => group.Last))
        .ThenBy(group => group.Key, StringComparer.Ordinal);

    public string Code => _session.Key;
    public string? Title => _title;
    public string Name => Code == "" ? (_english ? "Unlinked records" : "未关联记录")
        : _title is null ? Code : $"{Code} · {_title}";
    internal void SetTitle(string? title)
    {
        if (_title == title) return;
        _title = title;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
    }

    public string Summary
    {
        get
        {
            var turns = _session.Children.Count(group => group.Key != "");
            var count = _session.Totals.Count;
            var date = _session.Last.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
            return _english ? $"{date}   ·   {turns} {(turns == 1 ? "turn" : "turns")}   ·   {count:N0} {(count == 1 ? "record" : "records")}   ·   {_session.TotalTokens:N0} tokens"
                : $"{date}   ·   {turns} 轮问答   ·   {count:N0} 条记录   ·   {_session.TotalTokens:N0} Token";
        }
    }

    public string Cost => RequestRowViewModel.FormatGroupCost(_session.Totals);
    public bool Expanded
    {
        get => _open;
        set { if (SetProperty(ref _open, value) && value && Turns.Count == 0) AppendTurns(); }
    }
    public ObservableCollection<RequestTurnViewModel> Turns { get; } = [];
    public bool HasMore => Turns.Count < _session.Children.Count;
    public ICommand MoreTurns { get; }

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
            var page = await query(Cursor);
            token.ThrowIfCancellationRequested();
            foreach (var row in page.Rows) Requests.Add(new RequestRowViewModel(row, _english));
            Cursor = page.NextCursor;
            _failed = Requests.Count == 0;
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
