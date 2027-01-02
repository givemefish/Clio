using Clio.Application;

namespace Clio.Presentation;

/// <summary>分組排名的一列。</summary>
public sealed class GroupRowViewModel
{
    private readonly GroupRow _row;

    internal GroupRowViewModel(GroupRow row)
    {
        _row = row;
        Name = row.Key switch
        {
            GroupKey.Uri uri => uri.Stem ?? "（未記錄 URL）",
            GroupKey.Host host => $"{host.Environment ?? DisplayText.UnknownEnvironment} / {host.Name ?? DisplayText.UnknownHost}",
            GroupKey.Site site =>
                $"{site.Environment ?? DisplayText.UnknownEnvironment} / {site.HostName ?? DisplayText.UnknownHost} / {site.Name ?? DisplayText.UnknownSite}",
            _ => "",
        };
    }

    public GroupKey Key => _row.Key;

    /// <summary>完整名稱。URL 保留原字串，不解碼也不截短。</summary>
    public string Name { get; }

    public string Baseline => AnalysisText.Count(_row.Baseline.Requests);

    public string WithStatus => AnalysisText.Count(_row.Baseline.Errors.WithStatus);

    public string ServerErrors => AnalysisText.Count(_row.Baseline.Errors.ServerErrors);

    /// <summary>不套用狀態條件。沒有有效狀態時為「—」。</summary>
    public string ErrorRate => AnalysisText.Percent(_row.Baseline.Errors);

    public string Matches => AnalysisText.Count(_row.Matches);

    public string AccessibleName =>
        $"{Name}，基準 {Baseline} 筆，有狀態 {WithStatus} 筆，5xx {ServerErrors} 筆，5xx 比例 {ErrorRate}，符合 {Matches} 筆";

    public override string ToString() => AccessibleName;
}

/// <summary>分組排名。管理分組方式、排序、分頁與目前選取的一組，不改變分析條件。</summary>
public sealed class GroupListViewModel : ObservableObject
{
    public const int PageSize = 50;

    private readonly IAnalysisQueryService _queries;
    private readonly Func<AnalysisCriteria> _criteria;

    private GroupDimension _dimension = GroupDimension.Host;
    private GroupSort _sort;
    private int _pageNumber = 1;
    // 只換頁或排序時總數不變，查詢中仍可連續換頁。條件或分組方式改變後為 null。
    private long? _total;
    private GroupKey? _restoredKey;
    private GroupRowViewModel? _selected;

    internal GroupListViewModel(IAnalysisQueryService queries, Func<AnalysisCriteria> criteria, Action changed)
    {
        _queries = queries;
        _criteria = criteria;
        Panel = new("分組", () =>
        {
            Show();
            changed();
        });
        PreviousPageCommand = new(() => GoToPage(_pageNumber - 1), () => _pageNumber > 1);
        NextPageCommand = new(() => GoToPage(_pageNumber + 1), () => _pageNumber < PageCount);
    }

    /// <summary>選取的組改變。</summary>
    internal event Action? SelectionChanged;

    public AnalysisPanel<Page<GroupRow>> Panel { get; }

    public GroupDimension Dimension
    {
        get => _dimension;
        set
        {
            if (Set(ref _dimension, value))
            {
                _total = null;
                RaiseDimension();
                GoToPage(1);
            }
        }
    }

    public bool IsByUri { get => _dimension == GroupDimension.Uri; set => Choose(value, GroupDimension.Uri); }

    public bool IsByHost { get => _dimension == GroupDimension.Host; set => Choose(value, GroupDimension.Host); }

    public bool IsBySite { get => _dimension == GroupDimension.Site; set => Choose(value, GroupDimension.Site); }

    public string NameHeader => _dimension switch
    {
        GroupDimension.Uri => "URL",
        GroupDimension.Host => "環境 / 主機",
        _ => "環境 / 主機 / 站台",
    };

    public IReadOnlyList<string> SortOptions { get; } = ["5xx 筆數", "5xx 比例", "符合筆數"];

    public GroupSort Sort => _sort;

    public int SortIndex
    {
        get => (int)_sort;
        set
        {
            if (value >= 0 && Set(ref _sort, (GroupSort)value))
            {
                GoToPage(1);
            }
        }
    }

    public IReadOnlyList<GroupRowViewModel> Rows { get; private set; } = [];

    /// <summary>目前聚焦的一組。只用來檢視完整名稱與準備套用，不改變條件。</summary>
    public GroupRowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                Raise(nameof(SelectedName), nameof(HasSelected));
                SelectionChanged?.Invoke();
            }
        }
    }

    public bool HasSelected => _selected is not null;

    public string SelectedName => _selected?.Name ?? "";

    public int PageNumber => _pageNumber;

    public string PageText => _total is null ? "" : $"{(_total == 0 ? 0 : _pageNumber)} / {PageCount}";

    public string RangeText => _total switch
    {
        null => "",
        0 => "0 組",
        { } total => $"{AnalysisText.Count((_pageNumber - 1L) * PageSize + 1)}–{AnalysisText.Count(Math.Min((long)_pageNumber * PageSize, total))} / {AnalysisText.Count(total)} 組",
    };

    public bool IsEmpty => Panel.Value is { TotalCount: 0 };

    public RelayCommand PreviousPageCommand { get; }

    public RelayCommand NextPageCommand { get; }

    private long PageCount => ((_total ?? 0) + PageSize - 1) / PageSize;

    /// <summary>條件已改變。清除舊資料並回到第一頁，由呼叫端決定何時查詢。</summary>
    internal void Reset()
    {
        (_pageNumber, _total, _restoredKey) = (1, null, null);
        Panel.Reset();
    }

    /// <summary>在 <see cref="Reset"/> 之後、查詢之前還原先前的位置。</summary>
    internal void Restore(GroupDimension dimension, GroupSort sort, int pageNumber, GroupKey key)
    {
        (_dimension, _sort, _pageNumber, _restoredKey) = (dimension, sort, pageNumber, key);
        Raise(nameof(Dimension), nameof(Sort), nameof(SortIndex));
        RaiseDimension();
        RaisePage();
    }

    internal void Load()
    {
        var query = new GroupQuery(_criteria(), _dimension, _sort, _pageNumber, PageSize);
        _ = Panel.StartAsync(token => _queries.GetGroupsAsync(query, token));
    }

    private void Choose(bool isChecked, GroupDimension dimension)
    {
        // 選項按鈕取消勾選時也會回寫，只處理被選上的一個。
        if (isChecked)
        {
            Dimension = dimension;
        }
    }

    private void GoToPage(int number)
    {
        _pageNumber = number;
        _restoredKey = null;
        if (_criteria().Baseline.Background.Sources.IsNone)
        {
            RaisePage();
        }
        else
        {
            Load();
        }
    }

    private void Show()
    {
        Selected = null;
        if (Panel.Value is { } page)
        {
            _total = page.TotalCount;
            Rows = Array.AsReadOnly(page.Items.Select(r => new GroupRowViewModel(r)).ToArray());
        }
        else
        {
            Rows = [];
        }

        Raise(nameof(Rows), nameof(IsEmpty));
        if (Panel.IsReady && _restoredKey is { } key)
        {
            _restoredKey = null;
            Selected = Rows.FirstOrDefault(r => r.Key.Equals(key));
        }

        RaisePage();
    }

    private void RaiseDimension() => Raise(nameof(IsByUri), nameof(IsByHost), nameof(IsBySite), nameof(NameHeader));

    private void RaisePage()
    {
        Raise(nameof(PageNumber), nameof(PageText), nameof(RangeText));
        PreviousPageCommand.Refresh();
        NextPageCommand.Refresh();
    }
}
