using Clio.Application;

namespace Clio.Presentation;

public enum ExplorerTab
{
    Requests,
    Issues,
    Analysis,
}

/// <summary>一個工作階段的來源選擇、頁籤、分頁與明細。只保存目前一頁。</summary>
public sealed class ExplorerViewModel : ObservableObject
{
    public const int PageSize = 200;

    private readonly ILogQueryService _queries;
    private readonly SessionSummary _session;
    private readonly IAnalysisQueryService? _matches;
    private readonly GeoDatabaseViewModel? _geo;

    private CancellationTokenSource _pageCancellation = new();
    private CancellationTokenSource _detailCancellation = new();
    private CancellationTokenSource _locationCancellation = new();
    private bool _isProxyOutdated;
    private bool _isWide = true;
    private bool? _wideSourcePanel;
    private bool _narrowSourcePanel;
    private ExplorerTab _tab;
    private int _pageNumber = 1;
    private bool _isLoading;
    private bool _loadFailed;
    private bool _isCanceled;
    private bool _isFromAnalysis;
    // 由請求頁取得的符合筆數。條件或來源改變後為 null。
    private long? _matchTotal;
    private IReadOnlyList<RequestRowViewModel> _requests = [];
    private IReadOnlyList<IssueRowViewModel> _issues = [];
    private RowViewModel? _selectedRow;
    private DetailViewModel? _detail;

    internal ExplorerViewModel(
        ILogQueryService queries, SessionSummary session, TimeZoneSelection timeZone, IAnalysisQueryService? analysis = null,
        GeoDatabaseViewModel? geo = null, Action<ExportContext>? export = null)
    {
        _geo = geo;
        if (geo is not null)
        {
            geo.Changed += OnDatabaseChanged;
        }

        _queries = queries;
        _session = session;
        TimeZone = timeZone;
        TimeZone.Changed += ShowTimes;
        Selection = new(session.Sources);
        _matches = analysis;
        Analysis = analysis is null ? null : new(analysis, session, Selection, timeZone);
        _tab = RequestCount == 0 && IssueCount > 0 ? ExplorerTab.Issues : ExplorerTab.Requests;

        PreviousPageCommand = new(() => GoToPage(_pageNumber - 1), () => _pageNumber > 1);
        NextPageCommand = new(() => GoToPage(_pageNumber + 1), () => _pageNumber < PageCount);
        RetryPageCommand = new(() => _ = LoadPageAsync(), () => _loadFailed);
        CancelPageCommand = new(CancelPage, () => CanCancelPage);
        ReturnToAnalysisCommand = new(() => Tab = ExplorerTab.Analysis, () => HasAnalysis);
        HasExport = export is not null;
        ExportCommand = new(() => export!(CreateExportContext()), () => HasExport && IsListTab);
        OpenDetailCommand = new(OpenDetail, () => _selectedRow is not null);
        CloseDetailCommand = new(CloseDetail, () => _detail is not null);
        RetryDetailCommand = new(OpenDetail, () => _selectedRow is not null);
        ToggleSourcePanelCommand = new(() => IsSourcePanelOpen = !IsSourcePanelOpen);
        Selection.Changed += () =>
        {
            _matchTotal = null;
            Raise(nameof(IssueCount));
            Analysis?.OnSourcesChanged();
            GoToPage(1);
        };
        if (Analysis is not null)
        {
            Analysis.ConditionsChanged += OnConditionsChanged;
            Analysis.SummaryChanged += RaiseRequestCount;
            Analysis.ViewMatchesRequested += () =>
            {
                _isFromAnalysis = true;
                Tab = ExplorerTab.Requests;
            };
        }

        if (!IsSessionEmpty)
        {
            _ = LoadPageAsync();
        }
    }

    /// <summary>來源樹、標籤與查詢範圍共用的選取狀態。</summary>
    public SourceSelectionViewModel Selection { get; }

    public TimeZoneSelection TimeZone { get; }

    /// <summary>趨勢與統計。沒有提供統計查詢時為 <see langword="null"/>，不顯示該頁籤。</summary>
    public AnalysisViewModel? Analysis { get; }

    public bool HasAnalysis => Analysis is not null;

    public bool HasExport { get; }

    public bool IsAnalysisTab => _tab == ExplorerTab.Analysis;

    /// <summary>目前是請求或解析問題清單。</summary>
    public bool IsListTab => !IsAnalysisTab;

    /// <summary>請求頁套用分析條件，解析問題頁只依來源。明示清單的範圍。</summary>
    public string ListScopeText => !HasAnalysis ? ""
        : _tab == ExplorerTab.Issues ? "只依來源，不套用分析條件"
        : IsFiltered ? "已套用分析條件"
        : "";

    /// <summary>請求頁上方顯示條件與返回。由分析頁開啟時，即使條件已清除也可返回。</summary>
    public bool ShowsConditions => _tab == ExplorerTab.Requests && HasAnalysis && (IsFiltered || _isFromAnalysis);

    private bool IsFiltered => Analysis is { HasConditions: true };

    /// <summary>匯入後代理設定已變更。明細的推估來源仍採用匯入時的設定。</summary>
    public bool IsProxyOutdated { get => _isProxyOutdated; internal set => Set(ref _isProxyOutdated, value); }

    public string ImportedText => $"已匯入 {_session.Sources.Count} 個檔案";

    /// <summary>整批沒有請求也沒有問題。</summary>
    public bool IsSessionEmpty => _session.Sources.All(s => s is { RequestCount: 0, IssueCount: 0 });

    /// <summary>視窗是否夠寬，可並排顯示來源、清單與明細。由畫面設定。</summary>
    public bool IsWide
    {
        get => _isWide;
        set
        {
            if (Set(ref _isWide, value))
            {
                Raise(nameof(IsSourcePanelOpen));
            }
        }
    }

    /// <summary>
    /// 寬視窗有兩台以上具名主機時預設開啟，窄視窗預設收合。
    /// 兩種版面分別記住手動選擇，避免縮小視窗時來源突然蓋住清單。
    /// </summary>
    public bool IsSourcePanelOpen
    {
        get => _isWide ? _wideSourcePanel ?? Selection.HostTotal >= 2 : _narrowSourcePanel;
        set
        {
            if (value == IsSourcePanelOpen)
            {
                return;
            }

            if (_isWide)
            {
                _wideSourcePanel = value;
            }
            else
            {
                _narrowSourcePanel = value;
                if (value)
                {
                    // 窄視窗的來源與明細輪流覆蓋清單。
                    CloseDetail();
                }
            }

            Raise(nameof(IsSourcePanelOpen));
        }
    }

    public ExplorerTab Tab
    {
        get => _tab;
        set
        {
            if (Set(ref _tab, value))
            {
                _isFromAnalysis &= _tab != ExplorerTab.Analysis;
                Raise(nameof(TabIndex), nameof(SortText), nameof(IsAnalysisTab), nameof(IsListTab));
                RaiseConditions();
                ExportCommand.Refresh();
                GoToPage(1);
                if (IsAnalysisTab)
                {
                    Analysis?.Activate();
                }
                else
                {
                    Analysis?.Leave();
                }
            }
        }
    }

    public int TabIndex
    {
        get => (int)_tab;
        set
        {
            if (value >= 0)
            {
                Tab = (ExplorerTab)value;
            }
        }
    }

    /// <summary>所選來源中符合分析條件的請求。尚未查出時為 0，畫面使用 <see cref="RequestCountText"/>。</summary>
    public long RequestCount => KnownRequestCount ?? 0;

    public string RequestCountText => KnownRequestCount is { } count ? DisplayText.Grouped(count) : "…";

    public string RequestTabName => KnownRequestCount is { } count ? $"請求 {count} 筆" : "請求，筆數尚未完成";

    private long? KnownRequestCount => !IsFiltered || Selection.Scope.IsNone
        ? Selection.RequestCount
        : _matchTotal ?? Analysis!.Summary.Value?.Matches.Requests;

    public long IssueCount => Selection.IssueCount;

    public IReadOnlyList<RequestRowViewModel> Requests { get => _requests; private set => Set(ref _requests, value); }

    public IReadOnlyList<IssueRowViewModel> Issues { get => _issues; private set => Set(ref _issues, value); }

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }

    /// <summary>失敗或由使用者取消，可重試。</summary>
    public bool LoadFailed { get => _loadFailed; private set => Set(ref _loadFailed, value); }

    public string LoadFailedText => _isCanceled ? "已取消查詢，這一頁尚未完成。" : "無法載入這一頁。";

    /// <summary>套用分析條件的查詢可能較久，提供取消。</summary>
    public bool CanCancelPage => _isLoading && _tab == ExplorerTab.Requests && IsFiltered;

    public bool IsPageEmpty => IsListTab && !_isLoading && !_loadFailed && Total == 0;

    public string EmptyText => Selection.Scope.IsNone
        ? "尚未選取來源，請勾選檔案或清除篩選。"
        : _tab == ExplorerTab.Requests && IsFiltered ? "沒有符合分析條件的請求。"
        : _tab == ExplorerTab.Requests ? "所選來源沒有請求。" : "所選來源沒有解析問題。";

    public string SortText => _tab == ExplorerTab.Requests ? "依時間合併 ↑" : "依來源與行號";

    public int PageNumber => _pageNumber;

    public string PageText => Total is null ? "" : $"{(Total == 0 ? 0 : _pageNumber)} / {PageCount}";

    public string RangeText => Total switch
    {
        null => "",
        0 => "0 筆",
        { } total => $"{DisplayText.Grouped((_pageNumber - 1L) * PageSize + 1)}–{DisplayText.Grouped(Math.Min((long)_pageNumber * PageSize, total))} / {DisplayText.Grouped(total)} 筆",
    };

    public RequestRowViewModel? SelectedRequest
    {
        get => _selectedRow as RequestRowViewModel;
        set
        {
            if (_tab == ExplorerTab.Requests)
            {
                Select(value);
            }
        }
    }

    public IssueRowViewModel? SelectedIssue
    {
        get => _selectedRow as IssueRowViewModel;
        set
        {
            if (_tab == ExplorerTab.Issues)
            {
                Select(value);
            }
        }
    }

    /// <summary>開啟中的明細，關閉時為 <see langword="null"/>。</summary>
    public DetailViewModel? Detail
    {
        get => _detail;
        private set
        {
            if (Set(ref _detail, value))
            {
                CloseDetailCommand.Refresh();
            }
        }
    }

    public RelayCommand PreviousPageCommand { get; }

    public RelayCommand NextPageCommand { get; }

    public RelayCommand RetryPageCommand { get; }

    public RelayCommand CancelPageCommand { get; }

    /// <summary>回到分析頁。條件、分組頁碼與選取都保留。</summary>
    public RelayCommand ReturnToAnalysisCommand { get; }

    /// <summary>匯出目前範圍的全部符合列，包含尚未載入的頁面。</summary>
    public RelayCommand ExportCommand { get; }

    public RelayCommand OpenDetailCommand { get; }

    public RelayCommand CloseDetailCommand { get; }

    public RelayCommand RetryDetailCommand { get; }

    public RelayCommand ToggleSourcePanelCommand { get; }

    /// <summary>目前清單的總筆數，尚未查出時為 <see langword="null"/>。</summary>
    private long? Total => _tab switch
    {
        ExplorerTab.Requests => KnownRequestCount,
        ExplorerTab.Issues => IssueCount,
        _ => 0,
    };

    private long PageCount => ((Total ?? 0) + PageSize - 1) / PageSize;

    /// <summary>被新的工作階段取代時呼叫。之後回來的查詢結果都會捨棄。</summary>
    internal void Deactivate()
    {
        TimeZone.Changed -= ShowTimes;
        if (_geo is not null)
        {
            _geo.Changed -= OnDatabaseChanged;
        }

        Analysis?.Close();
        CloseDetail();
        Restart(ref _pageCancellation);
    }

    /// <summary>只重寫目前一頁的時間文字。列物件不變，因此保留選取、頁碼與捲動位置，也不需重新查詢。</summary>
    private void ShowTimes()
    {
        foreach (var row in _requests)
        {
            row.ShowTime(TimeZone.Zone);
        }

        _detail?.ShowTime(TimeZone.Zone);
    }

    /// <summary>固定開啟匯出當下的來源與條件。</summary>
    private ExportContext CreateExportContext()
    {
        var sources = new FieldLine("來源", Selection.ScopeText ?? Selection.SummaryText);
        return new(
            Analysis is null ? ExportScope.Requests(_session.Id, Selection.Scope) : ExportScope.Requests(Analysis.Criteria),
            [sources, .. Analysis?.ScopeLines ?? []],
            ExportScope.Issues(_session.Id, Selection.Scope),
            [sources],
            _tab == ExplorerTab.Issues);
    }

    private static CancellationTokenSource Restart(ref CancellationTokenSource current)
    {
        current.Cancel();
        return current = new();
    }

    private void OnConditionsChanged()
    {
        _matchTotal = null;
        RaiseConditions();
        if (_tab == ExplorerTab.Requests)
        {
            GoToPage(1);
        }
    }

    private void RaiseConditions()
    {
        Raise(nameof(ShowsConditions), nameof(ListScopeText));
        RaiseRequestCount();
    }

    private void RaiseRequestCount()
    {
        Raise(nameof(RequestCount), nameof(RequestCountText), nameof(RequestTabName));
        RaisePageState();
    }

    private void CancelPage()
    {
        Restart(ref _pageCancellation);
        _isCanceled = true;
        LoadFailed = true;
        IsLoading = false;
        RaisePageState();
    }

    private void GoToPage(int number)
    {
        _pageNumber = number;
        _ = LoadPageAsync();
    }

    private async Task LoadPageAsync()
    {
        // 權杖來源同時代表「目前這次查詢」。較早的查詢即使不理會取消，也無法寫入畫面。
        var current = Restart(ref _pageCancellation);
        Select(null);
        Requests = [];
        Issues = [];
        _isCanceled = false;
        LoadFailed = false;
        IsLoading = IsListTab && !Selection.Scope.IsNone;
        RaiseRequestCount();
        if (!IsLoading)
        {
            return;
        }

        if (_tab == ExplorerTab.Issues && KnownRequestCount is null)
        {
            // 解析問題頁不受分析條件影響，但請求頁籤仍要顯示符合筆數。
            Analysis!.EnsureSummary();
        }

        try
        {
            var query = new PageQuery(_session.Id, Selection.Scope, _pageNumber, PageSize);
            if (_tab == ExplorerTab.Requests)
            {
                var filtered = IsFiltered;
                var page = filtered
                    ? await _matches!.GetMatchesAsync(new(Analysis!.Criteria, _pageNumber, PageSize), current.Token)
                    : await _queries.GetRequestsAsync(query, current.Token);
                if (current == _pageCancellation)
                {
                    _matchTotal = filtered ? page.TotalCount : null;
                    Requests = [.. page.Items.Select(r => new RequestRowViewModel(r, Selection.Info(r.Key.SourceId), TimeZone.Zone))];
                }
            }
            else
            {
                var page = await _queries.GetIssuesAsync(query, current.Token);
                if (current == _pageCancellation)
                {
                    Issues = [.. page.Items.Select(i => new IssueRowViewModel(i, Selection.Info(i.Key.SourceId)))];
                }
            }
        }
        catch (Exception)
        {
            // 例外訊息可能含路徑或 SQL，畫面只提供重試。
            if (current == _pageCancellation)
            {
                LoadFailed = true;
            }
        }

        if (current == _pageCancellation)
        {
            IsLoading = false;
            RaiseRequestCount();
        }
    }

    private void RaisePageState()
    {
        Raise(nameof(PageNumber), nameof(PageText), nameof(RangeText), nameof(IsPageEmpty), nameof(EmptyText),
            nameof(LoadFailedText), nameof(CanCancelPage));
        PreviousPageCommand.Refresh();
        NextPageCommand.Refresh();
        RetryPageCommand.Refresh();
        CancelPageCommand.Refresh();
    }

    private void Select(RowViewModel? row)
    {
        if (ReferenceEquals(row, _selectedRow))
        {
            return;
        }

        _selectedRow = row;
        Raise(nameof(SelectedRequest), nameof(SelectedIssue));
        OpenDetailCommand.Refresh();
        RetryDetailCommand.Refresh();

        if (row is null)
        {
            CloseDetail();
        }
        else if (_detail is not null)
        {
            // 明細開啟時，上下移動會直接更新明細。
            OpenDetail();
        }
    }

    private void CloseDetail()
    {
        Restart(ref _detailCancellation);
        Restart(ref _locationCancellation);
        Detail = null;
    }

    private void OpenDetail()
    {
        if (_selectedRow is null || (_detail is { CanRetry: false } && _detail.Row == _selectedRow))
        {
            return;
        }

        var current = Restart(ref _detailCancellation);
        Restart(ref _locationCancellation);
        _narrowSourcePanel = false;
        Raise(nameof(IsSourcePanelOpen));
        var detail = new DetailViewModel(_selectedRow);
        Detail = detail;
        if (_selectedRow is RequestRowViewModel request)
        {
            _ = LoadDetailAsync(detail, request, current);
        }
    }

    private async Task LoadDetailAsync(DetailViewModel detail, RequestRowViewModel row, CancellationTokenSource current)
    {
        try
        {
            var result = await _queries.GetRequestDetailAsync(row.Key, current.Token);
            if (current != _detailCancellation)
            {
                return;
            }

            if (result is null)
            {
                detail.Fail("找不到這筆資料。", canRetry: false);
            }
            else
            {
                // 查詢通常立即完成，此時只更新畫面一次。
                var (locating, database, token) = StartLocating(result.Context.Origin);
                detail.Show(new(result, row, TimeZone.Zone, Completed(locating), database));
                _ = ShowLocationAsync(detail, locating, database, token);
            }
        }
        catch (Exception)
        {
            if (current == _detailCancellation)
            {
                detail.Fail("無法載入明細。", canRetry: true);
            }
        }
    }

    /// <summary>更換或停用資料庫後，重新查詢開啟中的明細。</summary>
    private void OnDatabaseChanged()
    {
        if (_detail is { Origin: { } origin } detail)
        {
            var (locating, database, token) = StartLocating(origin);
            detail.ShowLocation(Completed(locating), database);
            _ = ShowLocationAsync(detail, locating, database, token);
        }
    }

    private (Task<GeoLocation> Locating, GeoDatabaseInfo? Database, CancellationTokenSource Current) StartLocating(ClientOrigin origin)
    {
        var current = Restart(ref _locationCancellation);
        return _geo is null
            ? (Task.FromResult(GeoLocation.Without(GeoState.Disabled)), null, current)
            : (_geo.LocateAsync(origin, current.Token), _geo.Database, current);
    }

    private static GeoLocation? Completed(Task<GeoLocation> locating) => locating.IsCompletedSuccessfully ? locating.Result : null;

    /// <summary>補上較晚完成的查詢。已改選其他列或更換資料庫時捨棄。</summary>
    private async Task ShowLocationAsync(
        DetailViewModel detail, Task<GeoLocation> locating, GeoDatabaseInfo? database, CancellationTokenSource current)
    {
        if (locating.IsCompletedSuccessfully)
        {
            return;
        }

        GeoLocation location;
        try
        {
            location = await locating;
        }
        catch (Exception)
        {
            location = GeoLocation.Without(GeoState.Failed);
        }

        if (current == _locationCancellation)
        {
            detail.ShowLocation(location, database);
        }
    }
}
