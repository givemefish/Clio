using System.Globalization;
using Clio.Application;

namespace Clio.Presentation;

/// <summary>摘要的一格。</summary>
/// <param name="Label">指標名稱。</param>
/// <param name="Value">數值與單位。沒有樣本時為「—」。</param>
/// <param name="Detail">分子分母或樣本數。</param>
/// <param name="Command">可由這一格套用的條件。</param>
/// <param name="CommandText">按鈕文字。</param>
public sealed record SummaryItem(string Label, string Value, string Detail, RelayCommand? Command = null, string? CommandText = null)
{
    public string AccessibleName => $"{Label} {Value}，{Detail}";

    public bool HasCommand => Command is not null;

    /// <summary>輔助技術以此作為項目名稱。</summary>
    public override string ToString() => AccessibleName;
}

/// <summary>
/// 趨勢與統計。管理已套用的條件、框選預覽與查詢。
/// 來源或 URL、狀態改變時圖與摘要都重查，只改時段時圖不變，只重查摘要。
/// </summary>
public sealed class AnalysisViewModel : ObservableObject
{
    private const int StatusMissing = 6;
    private const int StatusCode = 7;

    private readonly IAnalysisQueryService _queries;
    private readonly SessionSummary _session;
    private readonly SourceSelectionViewModel _selection;
    private readonly TimeZoneSelection _timeZone;

    private bool _isActive;
    private UriFilter _uri = UriFilter.Any;
    private StatusFilter _status = StatusFilter.Any;
    private UtcTickRange? _period;

    private string _uriText = "";
    private UriFilter _draftUri = UriFilter.Any;
    private int _statusIndex;
    private string _statusCodeText = "";
    private string? _statusError;

    private bool _isEditingPeriod;
    private string _startText = "";
    private string _endText = "";
    private string? _startError;
    private string? _endError;

    private TrendMetric _metric;
    private bool _isTableOpen;
    private IReadOnlyList<TrendBucketRow> _rows = [];
    private int _anchor = -1;
    private int _current = -1;
    private int _hover = -1;
    private bool _isPreviewing;

    /// <summary>每次套用一組之前的狀態，最後一筆是上一步。只存在於這個工作階段。</summary>
    private readonly Stack<Step> _history = new();
    private bool _isApplyingStep;

    private sealed record Step(
        string Name, IReadOnlyList<int> Sources, UriFilter Uri, StatusFilter Status, UtcTickRange? Period,
        GroupDimension Dimension, GroupSort Sort, int PageNumber, GroupKey Key);

    internal AnalysisViewModel(
        IAnalysisQueryService queries, SessionSummary session, SourceSelectionViewModel selection, TimeZoneSelection timeZone)
    {
        _queries = queries;
        _session = session;
        _selection = selection;
        _timeZone = timeZone;
        _timeZone.Changed += ShowTimes;
        Summary = new("摘要", OnSummaryChanged);
        Trend = new("趨勢圖", OnTrendChanged);
        Groups = new(queries, () => Criteria, RaiseState);
        Groups.SelectionChanged += () => ApplyGroupCommand?.Refresh();

        ApplyCommand = new(Apply);
        ClearConditionsCommand = new(ClearConditions, () => HasConditions || HasPendingConditions);
        RemoveUriCommand = new(() => SetUri(UriFilter.Any), () => HasUri);
        RemoveStatusCommand = new(() => SetStatus(StatusFilter.Any), () => HasStatus);
        OnlyServerErrorsCommand = new(() => SetStatus(StatusFilter.Class(5)), () => _status != StatusFilter.Class(5));
        EditPeriodCommand = new(EditPeriod, () => !_isEditingPeriod && !HasNoTimes);
        ApplyPeriodCommand = new(ApplyPeriod, () => _isEditingPeriod);
        CancelEditPeriodCommand = new(CloseEditor, () => _isEditingPeriod);
        ClearPeriodCommand = new(() => SetPeriod(null), () => HasPeriod);
        CancelQueryCommand = new(CancelQuery, () => IsLoading);
        RetryCommand = new(Retry, () => CanRetry);
        ApplySelectionCommand = new(CommitSelection, () => _current >= 0);
        ApplyGroupCommand = new(ApplyGroup, () => CanApplyGroup);
        BackCommand = new(GoBack, () => _history.Count > 0);
        ViewMatchesCommand = new(() => ViewMatchesRequested?.Invoke(), () => HasSelection);
    }

    /// <summary>已套用的條件改變，舊結果已清除。</summary>
    internal event Action? ConditionsChanged;

    /// <summary>摘要完成、失敗或重新開始。</summary>
    internal event Action? SummaryChanged;

    internal event Action? ViewMatchesRequested;

    /// <summary>以目前已套用的條件開啟請求頁。尚未套用的輸入不列入。</summary>
    public RelayCommand ViewMatchesCommand { get; }

    public AnalysisPanel<AnalysisSummary> Summary { get; }

    public AnalysisPanel<Trend> Trend { get; }

    /// <summary>分組比較，與摘要使用同一份條件。</summary>
    public GroupListViewModel Groups { get; }

    public bool IsLoading => Summary.IsLoading || Trend.IsLoading || Groups.Panel.IsLoading;

    public bool CanRetry => Summary.CanRetry || Trend.CanRetry || Groups.Panel.CanRetry;

    /// <summary>沒有選取來源，不顯示任何統計。</summary>
    public bool IsSelectionEmpty => _selection.Scope.IsNone;

    public bool HasSelection => !IsSelectionEmpty;

    // 條件 ---------------------------------------------------------------

    /// <summary>尚未套用的 URL，空白代表不限。以原字串精確比對，不修剪也不解碼。</summary>
    public string UriText
    {
        get => _uriText;
        set
        {
            if (Set(ref _uriText, value))
            {
                _draftUri = value.Length == 0 ? UriFilter.Any : UriFilter.Exactly(value);
                Raise(nameof(UriHint));
                RaiseDraft();
            }
        }
    }

    /// <summary>欄位空白時的提示。由分組套用「未記錄」時沒有對應的文字可輸入。</summary>
    public string UriHint => _draftUri is UriFilter.MissingUri ? "未記錄" : "不限";

    public IReadOnlyList<string> StatusOptions { get; } = ["全部", "1xx", "2xx", "3xx", "4xx", "5xx", "未記錄", "指定狀態碼"];

    public int StatusIndex
    {
        get => _statusIndex;
        set
        {
            if (value >= 0 && Set(ref _statusIndex, value))
            {
                StatusError = null;
                Raise(nameof(IsStatusCode));
                RaiseDraft();
            }
        }
    }

    public bool IsStatusCode => _statusIndex == StatusCode;

    public string StatusCodeText
    {
        get => _statusCodeText;
        set
        {
            if (Set(ref _statusCodeText, value))
            {
                StatusError = null;
                RaiseDraft();
            }
        }
    }

    public string? StatusError { get => _statusError; private set => Set(ref _statusError, value); }

    public bool HasUri => _uri != UriFilter.Any;

    public bool HasStatus => _status != StatusFilter.Any;

    public bool HasPeriod => _period is not null;

    public bool HasConditions => HasUri || HasStatus || HasPeriod;

    /// <summary>輸入欄與已套用的條件不同。</summary>
    public bool HasPendingConditions => _draftUri != _uri || DraftStatus != _status;

    public string UriTag => _uri switch
    {
        UriFilter.ExactUri exact => $"URL：{exact.Value}",
        UriFilter.MissingUri => "URL：未記錄",
        _ => "",
    };

    public string PeriodTag => HasPeriod ? $"時段：{PeriodText}" : "";

    public string StatusTag => HasStatus ? $"狀態：{StatusName}" : "";

    /// <summary>已套用的條件，沒有限制的項目也列出。</summary>
    internal IReadOnlyList<FieldLine> ScopeLines =>
    [
        new("時段", PeriodText),
        new("URL", _uri switch
        {
            UriFilter.ExactUri exact => exact.Value,
            UriFilter.MissingUri => DisplayText.NotRecorded,
            _ => "不限",
        }),
        new("狀態", StatusName),
    ];

    public RelayCommand ApplyCommand { get; }

    /// <summary>清除 URL、狀態與時段。保留來源與時區。</summary>
    public RelayCommand ClearConditionsCommand { get; }

    public RelayCommand RemoveUriCommand { get; }

    public RelayCommand RemoveStatusCommand { get; }

    public RelayCommand OnlyServerErrorsCommand { get; }

    private string StatusName => _status switch
    {
        StatusFilter.MissingStatus => "未記錄",
        StatusFilter.StatusRange range when range.First == range.Last => range.First.ToString(CultureInfo.InvariantCulture),
        StatusFilter.StatusRange range => $"{range.First / 100}xx",
        _ => "全部",
    };

    /// <summary>輸入中的狀態條件，狀態碼無效時為 <see langword="null"/>。</summary>
    private StatusFilter? DraftStatus => _statusIndex switch
    {
        0 => StatusFilter.Any,
        StatusMissing => StatusFilter.Missing,
        StatusCode => int.TryParse(_statusCodeText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code is >= 100 and <= 999
            ? StatusFilter.Code(code)
            : null,
        var digit => StatusFilter.Class(digit),
    };

    // 時段 ---------------------------------------------------------------

    public string PeriodText => _period is null ? "不限時間" : AnalysisText.UtcRange(_period);

    /// <summary>顯示時區的同一段時間，以及與圖的關係。</summary>
    public string PeriodNote
    {
        get
        {
            if (_period is not { } period)
            {
                return "";
            }

            var local = _timeZone.IsUtc ? "" : AnalysisText.Range(period, _timeZone.Zone) + "。";
            return local + (_rows.Count == 0 ? ""
                : SelectedBuckets is not var (first, last) ? "這個時段不在圖表範圍內。"
                : _rows[first].Range.Start < period.Start || _rows[last].Range.End > period.End ? "時段未對齊桶邊界，摘要採精確時段，圖仍顯示完整的桶。"
                : "");
        }
    }

    public bool IsEditingPeriod
    {
        get => _isEditingPeriod;
        private set
        {
            if (Set(ref _isEditingPeriod, value))
            {
                RefreshCommands();
            }
        }
    }

    public string StartText { get => _startText; set => SetInput(ref _startText, value, nameof(StartText)); }

    public string EndText { get => _endText; set => SetInput(ref _endText, value, nameof(EndText)); }

    public string? StartError { get => _startError; private set => Set(ref _startError, value); }

    public string? EndError { get => _endError; private set => Set(ref _endError, value); }

    public RelayCommand EditPeriodCommand { get; }

    public RelayCommand ApplyPeriodCommand { get; }

    public RelayCommand CancelEditPeriodCommand { get; }

    public RelayCommand ClearPeriodCommand { get; }

    // 摘要 ---------------------------------------------------------------

    public IReadOnlyList<SummaryItem> SummaryItems { get; private set; } = [];

    /// <summary>沒有符合的請求時，說明原因與可做的事。</summary>
    public string SummaryNote { get; private set; } = "";

    // 趨勢圖 -------------------------------------------------------------

    public IReadOnlyList<string> MetricOptions { get; } = ["請求數", "5xx 比例", "P95 耗時", "送出", "收到"];

    public int MetricIndex
    {
        get => (int)_metric;
        set
        {
            if (value >= 0 && Set(ref _metric, (TrendMetric)value))
            {
                Scale = CreateScale();
                Raise(nameof(Metric), nameof(Scale), nameof(MetricNote), nameof(Readout));
            }
        }
    }

    public TrendMetric Metric => _metric;

    public string MetricNote => _metric switch
    {
        TrendMetric.Requests => HasStatus ? "深色為符合狀態條件，淺色為背景。" : "",
        TrendMetric.ErrorRate => "線中斷代表沒有可用狀態，不是 0%。比例不套用狀態條件。",
        TrendMetric.Latency => "線中斷代表沒有耗時樣本，不是 0 ms。",
        _ => "貼齊底線的短線代表 0 B，空白代表沒有樣本。",
    };

    public AxisScale Scale { get; private set; } = AxisScale.Create(TrendMetric.Requests, 0);

    public IReadOnlyList<TrendBucketRow> Rows { get => _rows; private set => Set(ref _rows, value); }

    public bool HasChart => _rows.Count > 0;

    /// <summary>背景有請求，但全都沒有時間。</summary>
    public bool HasNoTimes => Trend.Value is { Layout: null, MissingTime: > 0 };

    /// <summary>粒度、背景筆數與未入圖的筆數。</summary>
    public string TrendText { get; private set; } = "";

    /// <summary>沒有圖可以畫時的說明。</summary>
    public string TrendNote { get; private set; } = "";

    public bool IsTableOpen { get => _isTableOpen; set => Set(ref _isTableOpen, value); }

    /// <summary>目前時段涵蓋或部分涵蓋的首尾桶。</summary>
    public (int First, int Last)? SelectedBuckets
    {
        get
        {
            if (_period is not { } period)
            {
                return null;
            }

            var covered = _rows.Where(r => r.Range.Start < period.End && r.Range.End > period.Start).ToList();
            return covered.Count == 0 ? null : (covered[0].Index, covered[^1].Index);
        }
    }

    /// <summary>尚未套用的框選。</summary>
    public (int First, int Last)? PreviewBuckets =>
        _isPreviewing ? (Math.Min(_anchor, _current), Math.Max(_anchor, _current)) : null;

    /// <summary>鍵盤所在的桶，沒有時為 -1。</summary>
    public int CurrentIndex => _current;

    /// <summary>游標所在的桶，沒有時為 -1。只影響讀值。</summary>
    public int HoverIndex
    {
        get => _hover;
        set
        {
            if (Set(ref _hover, value >= 0 && value < _rows.Count ? value : -1))
            {
                Raise(nameof(Readout));
            }
        }
    }

    public string Readout => _isPreviewing && Trend.Value?.Layout is { } layout
        ? $"預覽 {AnalysisText.UtcRange(layout.Select(_anchor, _current))}。放開滑鼠或按 Enter 套用，Esc 取消。"
        : (Row(_hover) ?? Row(_current)) is { } row ? row.Describe(_metric)
        : "在圖上拖曳可選取時段。鍵盤以左右鍵移動、Shift 延伸、Enter 套用。";

    public RelayCommand CancelQueryCommand { get; }

    public RelayCommand RetryCommand { get; }

    /// <summary>套用目前的桶或框選範圍。</summary>
    public RelayCommand ApplySelectionCommand { get; }

    /// <summary>移到某一桶。延伸時保留起點，成為尚未套用的框選。</summary>
    public void MoveTo(int index, bool extend)
    {
        if (_rows.Count == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, _rows.Count - 1);
        if (!extend || _anchor < 0)
        {
            _anchor = extend && _current >= 0 ? _current : index;
        }

        _current = index;
        _isPreviewing = extend;
        RaiseSelection();
    }

    /// <summary>首尾兩桶的完整範圍。先後順序不影響結果。</summary>
    public void CommitSelection()
    {
        if (_current < 0 || Trend.Value?.Layout is not { } layout)
        {
            return;
        }

        var range = layout.Select(_anchor, _current);
        _isPreviewing = false;
        _anchor = _current;
        RaiseSelection();
        SetPeriod(range);
    }

    /// <returns>原本是否有尚未套用的框選。</returns>
    public bool CancelSelection()
    {
        if (!_isPreviewing)
        {
            return false;
        }

        _isPreviewing = false;
        _current = _anchor;
        RaiseSelection();
        return true;
    }

    // 分組 ---------------------------------------------------------------

    /// <summary>以選取的一組縮小範圍。主機與站台只保留目前已勾選的該組檔案，URL 取代 URL 條件。</summary>
    public RelayCommand ApplyGroupCommand { get; }

    /// <summary>還原上次套用一組之前的來源、條件、分組與頁碼。</summary>
    public RelayCommand BackCommand { get; }

    public string BackText => _history.TryPeek(out var step) ? $"還原到套用「{step.Name}」之前" : "";

    /// <summary>套用後範圍會改變才可套用。</summary>
    private bool CanApplyGroup => Groups.Selected is { } row
        && (row.Key is GroupKey.Uri uri ? uri.ToFilter() != _uri : _selection.SelectedIds.Except(SourcesOf(row.Key)).Any());

    private IReadOnlyList<int> SourcesOf(GroupKey key) => SourceGroup.Create(
        _session.Sources, key is GroupKey.Host ? GroupDimension.Host : GroupDimension.Site).FirstOrDefault(g => g.Key.Equals(key))?.SourceIds ?? [];

    private void ApplyGroup()
    {
        var row = Groups.Selected!;
        _history.Push(new(row.Name, _selection.SelectedIds, _uri, _status, _period,
            Groups.Dimension, Groups.Sort, Groups.PageNumber, row.Key));
        if (row.Key is GroupKey.Uri uri)
        {
            SetUri(uri.ToFilter());
        }
        else
        {
            _selection.Narrow(SourcesOf(row.Key));
        }

        RaiseHistory();
    }

    private void GoBack()
    {
        var step = _history.Pop();
        CloseEditor();
        ShowUri(step.Uri);
        ShowStatus(step.Status);
        (_uri, _status, _period) = (step.Uri, step.Status, step.Period);

        // 來源與條件一起還原，只重查一次。
        _isApplyingStep = true;
        _selection.Restore(step.Sources);
        _isApplyingStep = false;
        RaiseConditions();
        Raise(nameof(IsSelectionEmpty), nameof(HasSelection));
        Invalidate(trend: true);
        Groups.Restore(step.Dimension, step.Sort, step.PageNumber, step.Key);
        ConditionsChanged?.Invoke();
        LoadIfActive();
        RaiseHistory();
    }

    private void RaiseHistory()
    {
        Raise(nameof(BackText));
        BackCommand.Refresh();
    }

    // 查詢 ---------------------------------------------------------------

    /// <summary>分析頁第一次或再次顯示。只有尚未查過目前條件時才查詢。</summary>
    internal void Activate()
    {
        _isActive = true;
        if (HasSelection)
        {
            if (Trend.State == PanelState.Idle)
            {
                LoadTrend();
            }

            if (Summary.State == PanelState.Idle)
            {
                LoadSummary();
            }

            if (Groups.Panel.State == PanelState.Idle)
            {
                Groups.Load();
            }
        }
    }

    /// <summary>不在分析頁但需要符合筆數時，只查摘要。</summary>
    internal void EnsureSummary()
    {
        if (HasSelection && Summary.State == PanelState.Idle)
        {
            LoadSummary();
        }
    }

    /// <summary>離開分析頁。進行中的查詢會繼續，之後的條件變更等回來再查。</summary>
    internal void Leave() => _isActive = false;

    internal void OnSourcesChanged()
    {
        if (_isApplyingStep)
        {
            return;
        }

        Raise(nameof(IsSelectionEmpty), nameof(HasSelection));
        Invalidate(trend: true);
        LoadIfActive();
    }

    /// <summary>被新的工作階段取代時呼叫。</summary>
    internal void Close()
    {
        _isActive = false;
        _timeZone.Changed -= ShowTimes;
        Trend.Reset();
        Summary.Reset();
        Groups.Reset();
    }

    private void Invalidate(bool trend)
    {
        // 先讓所有區塊都離開舊條件，再開始查詢，畫面不會混用不同條件的結果。
        if (trend)
        {
            Trend.Reset();
        }

        Summary.Reset();
        Groups.Reset();
    }

    private void LoadIfActive()
    {
        if (_isActive)
        {
            Activate();
        }
    }

    private void LoadTrend()
    {
        var query = new TrendQuery(Background, _status);
        _ = Trend.StartAsync(token => _queries.GetTrendAsync(query, token));
    }

    private void LoadSummary()
    {
        var criteria = Criteria;
        _ = Summary.StartAsync(token => _queries.GetSummaryAsync(criteria, token));
    }

    private AnalysisBackground Background => new(_session.Id, _selection.Scope, _uri);

    /// <summary>目前已套用的條件。</summary>
    internal AnalysisCriteria Criteria => new(new(Background, _period), _status);

    private void CancelQuery()
    {
        Trend.Cancel();
        Summary.Cancel();
        Groups.Panel.Cancel();
    }

    private void Retry()
    {
        // 先記下狀態。開始其中一個查詢不可影響另一個的判斷。
        var (trend, summary, groups) = (Trend.CanRetry, Summary.CanRetry, Groups.Panel.CanRetry);
        if (trend)
        {
            LoadTrend();
        }

        if (summary)
        {
            LoadSummary();
        }

        if (groups)
        {
            Groups.Load();
        }
    }

    private void Apply()
    {
        if (DraftStatus is not { } status)
        {
            StatusError = "請輸入 100 至 999 的三位狀態碼。";
            return;
        }

        StatusError = null;
        SetConditions(_draftUri, status, _period);
    }

    private void SetUri(UriFilter uri)
    {
        ShowUri(uri);
        SetConditions(uri, _status, _period);
    }

    private void SetStatus(StatusFilter status)
    {
        ShowStatus(status);
        SetConditions(_uri, status, _period);
    }

    private void SetPeriod(UtcTickRange? period)
    {
        CloseEditor();
        SetConditions(_uri, _status, period);
    }

    private void ClearConditions()
    {
        ShowUri(UriFilter.Any);
        ShowStatus(StatusFilter.Any);
        StatusCodeText = "";
        CloseEditor();
        SetConditions(UriFilter.Any, StatusFilter.Any, null);
    }

    private void SetConditions(UriFilter uri, StatusFilter status, UtcTickRange? period)
    {
        var trend = uri != _uri || status != _status;
        if (!trend && period == _period)
        {
            return;
        }

        (_uri, _status, _period) = (uri, status, period);
        RaiseConditions();
        Invalidate(trend);
        ConditionsChanged?.Invoke();
        LoadIfActive();
    }

    private void RaiseConditions()
    {
        Raise(nameof(HasUri), nameof(HasStatus), nameof(HasPeriod), nameof(HasConditions), nameof(UriTag), nameof(StatusTag),
            nameof(PeriodText), nameof(PeriodTag), nameof(MetricNote));
        RaiseDraft();
        RaiseSelection();
    }

    private void ShowStatus(StatusFilter status)
    {
        if (status is StatusFilter.StatusRange { First: var first, Last: var last } && first == last)
        {
            StatusCodeText = first.ToString(CultureInfo.InvariantCulture);
        }

        StatusIndex = status switch
        {
            StatusFilter.AnyStatus => 0,
            StatusFilter.MissingStatus => StatusMissing,
            StatusFilter.StatusRange range when range.First != range.Last => range.First / 100,
            _ => StatusCode,
        };
    }

    /// <summary>讓輸入欄與條件一致。</summary>
    private void ShowUri(UriFilter uri)
    {
        UriText = (uri as UriFilter.ExactUri)?.Value ?? "";
        _draftUri = uri;
        Raise(nameof(UriHint));
        RaiseDraft();
    }

    private void EditPeriod()
    {
        // 沒有時段時，以整張圖的範圍作為起點。
        var range = _period ?? (_rows.Count > 0 ? new UtcTickRange(_rows[0].Range.Start, _rows[^1].Range.End) : null);
        StartText = range is null ? "" : AnalysisText.Utc(range.Start);
        EndText = range is null ? "" : AnalysisText.Utc(range.End);
        StartError = EndError = null;
        IsEditingPeriod = true;
    }

    private void ApplyPeriod()
    {
        const string format = "請輸入 UTC 日期時間，例如 2026-08-01 10:01:59.9999999。";
        var start = AnalysisText.ParseUtc(_startText);
        var end = AnalysisText.ParseUtc(_endText);
        // 起點不可是最大合法時間的下一個 tick。
        StartError = start is null or UtcTickRange.MaxEnd ? format : null;
        EndError = end is null ? format : StartError is null && end <= start ? "終點必須晚於起點。" : null;
        if (StartError is null && EndError is null)
        {
            SetPeriod(new(start!.Value, end!.Value));
        }
    }

    private void CloseEditor()
    {
        StartError = EndError = null;
        IsEditingPeriod = false;
    }

    private void SetInput(ref string field, string value, string name)
    {
        if (Set(ref field, value, name))
        {
            // 起訖互相比較，任一欄改變都重新判斷。
            StartError = EndError = null;
        }
    }

    private void OnSummaryChanged()
    {
        if (Summary.Value is { } summary)
        {
            var (baseline, matches) = (summary.Baseline, summary.Matches);
            SummaryItems =
            [
                new("符合請求", AnalysisText.Count(matches.Requests), $"基準 {AnalysisText.Count(baseline.Requests)} 筆"),
                new("5xx 比例", AnalysisText.Percent(baseline.Errors),
                    $"{AnalysisText.Count(baseline.Errors.ServerErrors)} / {AnalysisText.Count(baseline.Errors.WithStatus)} 筆有狀態",
                    OnlyServerErrorsCommand, "只看 5xx"),
                new("缺狀態", AnalysisText.Count(baseline.MissingStatus), "筆，不列入比例"),
                new("P95 耗時", AnalysisText.Milliseconds(matches.Latency), Samples(matches.Latency.Samples)),
                new("送出", AnalysisText.Bytes(matches.Sent), Samples(matches.Sent.Samples)),
                new("收到", AnalysisText.Bytes(matches.Received), Samples(matches.Received.Samples)),
            ];
            SummaryNote = matches.Requests > 0 ? ""
                : baseline.Requests > 0 ? "沒有符合狀態條件的請求。可移除狀態條件，基準統計仍可比較。"
                : HasPeriod ? "這個時段沒有請求。可清除時段或改用其他條件。"
                : HasUri ? "沒有符合 URL 條件的請求。可移除 URL 條件。"
                : "所選來源沒有請求。";
        }
        else
        {
            SummaryItems = [];
            SummaryNote = "";
        }

        Raise(nameof(SummaryItems), nameof(SummaryNote));
        RaiseState();
        SummaryChanged?.Invoke();
    }

    private static string Samples(long count) => $"{AnalysisText.Count(count)} 筆樣本";

    private void OnTrendChanged()
    {
        _anchor = _current = _hover = -1;
        _isPreviewing = false;
        var trend = Trend.Value;
        Rows = trend is null ? [] : [.. trend.Buckets.Select((b, i) => new TrendBucketRow(i, b, _timeZone.Zone))];
        Scale = CreateScale();
        TrendText = trend is null ? ""
            : (trend.Layout is { } layout ? AnalysisText.Width(layout.Width) + "　" : "")
                + $"背景 {AnalysisText.Count(_rows.Sum(r => r.BackgroundCount) + trend.MissingTime)} 筆"
                + (trend.MissingTime > 0 ? $"，缺時 {AnalysisText.Count(trend.MissingTime)} 筆未入圖" : "");
        TrendNote = trend is null or { Layout: not null } ? ""
            : trend.MissingTime > 0 ? $"{AnalysisText.Count(trend.MissingTime)} 筆請求都沒有時間，無法繪圖或框選。摘要可在不限時間時查看。"
            : "沒有可繪製的請求。";
        Raise(nameof(Scale), nameof(HasChart), nameof(HasNoTimes), nameof(TrendText), nameof(TrendNote));
        RaiseSelection();
        RaiseState();
    }

    private AxisScale CreateScale() =>
        AxisScale.Create(_metric, _rows.Count == 0 ? 0 : _rows.Max(r => Math.Max(r.Value(_metric) ?? 0, r.Reference(_metric) ?? 0)));

    /// <summary>只重寫時間文字，不重新查詢，已套用的 UTC 時段不變。</summary>
    private void ShowTimes()
    {
        foreach (var row in _rows)
        {
            row.ShowTime(_timeZone.Zone);
        }

        Raise(nameof(PeriodNote), nameof(Readout), nameof(AxisLabels));
    }

    /// <summary>每桶起點的橫軸文字。圖上的時差不只一種時附上時差，重複的時刻才分得出來。</summary>
    public IReadOnlyList<string> AxisLabels
    {
        get
        {
            var starts = _rows.Select(r => AnalysisText.Local(r.Range.Start, _timeZone.Zone)).ToList();
            var format = starts.All(t => t.TimeOfDay == TimeSpan.Zero) ? "yyyy-MM-dd"
                : starts.Any(t => t.Date != starts[0].Date) ? "MM-dd HH:mm"
                : "HH:mm";
            if (starts.Any(t => t.Offset != starts[0].Offset))
            {
                format += " zzz";
            }

            return [.. starts.Select(t => t.ToString(format, CultureInfo.InvariantCulture))];
        }
    }

    private TrendBucketRow? Row(int index) => index >= 0 && index < _rows.Count ? _rows[index] : null;

    private void RaiseDraft()
    {
        Raise(nameof(HasPendingConditions));
        RefreshCommands();
    }

    private void RaiseSelection()
    {
        Raise(nameof(SelectedBuckets), nameof(PreviewBuckets), nameof(CurrentIndex), nameof(Readout), nameof(PeriodNote));
        ApplySelectionCommand.Refresh();
    }

    private void RaiseState()
    {
        Raise(nameof(IsLoading), nameof(CanRetry));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        ClearConditionsCommand.Refresh();
        RemoveUriCommand.Refresh();
        RemoveStatusCommand.Refresh();
        OnlyServerErrorsCommand.Refresh();
        EditPeriodCommand.Refresh();
        ApplyPeriodCommand.Refresh();
        CancelEditPeriodCommand.Refresh();
        ClearPeriodCommand.Refresh();
        CancelQueryCommand.Refresh();
        RetryCommand.Refresh();
        ApplyGroupCommand.Refresh();
        ViewMatchesCommand.Refresh();
    }
}
