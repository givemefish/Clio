using Clio.Application;

namespace Clio.Presentation;

/// <summary>一個來源的顯示文字。缺值在此轉為「未指定」，不寫回契約。</summary>
public sealed class SourceInfo
{
    internal SourceInfo(SourceSummary summary, string file)
    {
        Id = summary.SourceId;
        Environment = summary.Attribution.Environment ?? DisplayText.UnknownEnvironment;
        Host = summary.Attribution.Host ?? DisplayText.UnknownHost;
        Site = summary.Attribution.Site ?? DisplayText.UnknownSite;
        File = file;
        Evidence = DisplayText.Evidence(summary.Attribution);
    }

    public int Id { get; }

    public string Environment { get; }

    public string Host { get; }

    public string Site { get; }

    /// <summary>檔名。同一站台內重名時附來源序號。</summary>
    public string File { get; }

    public string Evidence { get; }
}

public enum SourceLevel
{
    All,
    Environment,
    Host,
    Site,
    File,
}

/// <summary>來源樹的一個節點。勾選狀態由 <see cref="SourceSelectionViewModel"/> 計算。</summary>
public sealed class SourceNode : ObservableObject
{
    private bool _isExpanded;
    private bool _isSelected;
    private int _selectedCount;

    internal SourceNode(
        SourceLevel level, string name, IReadOnlyList<SourceNode> children, IReadOnlyList<int> ids, Action<SourceNode> toggle)
    {
        Level = level;
        Name = name;
        Children = children;
        Ids = ids;
        ToggleCommand = new(() => toggle(this));
    }

    public SourceLevel Level { get; }

    public string Name { get; }

    public IReadOnlyList<SourceNode> Children { get; }

    /// <summary>底下全部檔案的來源 ID。</summary>
    public IReadOnlyList<int> Ids { get; }

    /// <summary>勾選或取消底下全部檔案。部分勾選時改為全選。</summary>
    public RelayCommand ToggleCommand { get; }

    /// <summary>只影響顯示，與勾選無關。</summary>
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

    /// <summary>樹狀清單目前的鍵盤位置，與勾選無關。</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary><see langword="null"/> 代表部分勾選。</summary>
    /// <remarks>
    /// 設定不同的值等同按一次 <see cref="ToggleCommand"/>。輔助技術的切換只改變核取方塊的值，不會觸發命令。
    /// </remarks>
    public bool? IsChecked
    {
        get => _selectedCount == 0 ? false : _selectedCount == Ids.Count ? true : null;
        set
        {
            if (value != IsChecked)
            {
                ToggleCommand.Execute();
            }
        }
    }

    public string CountText => $"{_selectedCount}/{Ids.Count}";

    public bool ShowCount => Level != SourceLevel.File;

    /// <summary>螢幕助讀程式讀出的名稱、三態與數量。</summary>
    public string AccessibleName
    {
        get
        {
            var state = IsChecked switch { true => "已選取", false => "未選取", null => "部分選取" };
            return ShowCount ? $"{Name}，{state}，{_selectedCount} / {Ids.Count} 個檔案" : $"{Name}，{state}";
        }
    }

    public override string ToString() => AccessibleName;

    /// <summary>由下而上更新，傳回已選檔案數。</summary>
    internal int Refresh(IReadOnlySet<int> selected)
    {
        var count = Children.Count == 0 ? Ids.Count(selected.Contains) : Children.Sum(c => c.Refresh(selected));
        if (count != _selectedCount)
        {
            _selectedCount = count;
            Raise(nameof(IsChecked), nameof(CountText), nameof(AccessibleName));
        }

        return count;
    }
}

/// <summary>篩選標籤。移除時只取消這些檔案。</summary>
public sealed class SourceChip
{
    internal SourceChip(string name, Action remove)
    {
        Name = name;
        RemoveCommand = new(remove);
    }

    public string Name { get; }

    public string RemoveText => $"移除 {Name}";

    public RelayCommand RemoveCommand { get; }

    public override string ToString() => Name;
}

/// <summary>來源樹、標籤、統計與查詢範圍共用的一份選取狀態。</summary>
public sealed class SourceSelectionViewModel : ObservableObject
{
    private readonly List<SourceSummary> _sources;
    private readonly Dictionary<int, SourceInfo> _infos = [];
    private readonly Dictionary<int, (int Number, SourceAttribution Attribution)> _byId;
    private readonly HashSet<string> _hostsInSeveralEnvironments;
    private HashSet<int> _selected = [];

    internal SourceSelectionViewModel(IReadOnlyList<SourceSummary> sources)
    {
        _sources = [.. sources.Select(s => s with { Attribution = Normalize(s.Attribution) })];
        _byId = _sources.Index().ToDictionary(s => s.Item.SourceId, s => (s.Index + 1, s.Item.Attribution));
        _hostsInSeveralEnvironments = _sources
            .GroupBy(s => s.Attribution.Host ?? "", Names)
            .Where(g => g.Select(s => s.Attribution.Environment ?? "").Distinct(Names).Skip(1).Any())
            .Select(g => g.Key)
            .ToHashSet(Names);
        HostTotal = Count(_sources, s => s.Attribution.Host is not null, HostKey);

        var environments = Branches(_sources, SourceLevel.Environment);
        Root = new(SourceLevel.All, "全部來源", environments, [.. _sources.Select(s => s.SourceId)], Toggle);
        Expand(Root);
        ClearFilterCommand = new(() => Apply(Root.Ids), () => !Scope.IsAll);
        Apply(Root.Ids);
    }

    /// <summary>查詢範圍改變。</summary>
    internal event Action? Changed;

    private static StringComparer Names => StringComparer.OrdinalIgnoreCase;

    public SourceNode Root { get; }

    /// <summary>供 TreeView 繫結的單一根節點。</summary>
    public IReadOnlyList<SourceNode> Nodes => [Root];

    public SourceScope Scope { get; private set; } = SourceScope.None;

    public long RequestCount { get; private set; }

    public long IssueCount { get; private set; }

    /// <summary>部分選取時的標籤。全選或未選時為空，改用 <see cref="ScopeText"/>。</summary>
    public IReadOnlyList<SourceChip> Chips { get; private set; } = [];

    public string? ScopeText => Scope.IsAll ? "全部來源" : Scope.IsNone ? "未選取來源" : null;

    /// <summary>全部具名主機數，環境不同時分開計算。</summary>
    public int HostTotal { get; }

    public string SummaryText { get; private set; } = "";

    public RelayCommand ClearFilterCommand { get; }

    /// <summary>目前勾選的來源 ID 快照。</summary>
    internal IReadOnlyList<int> SelectedIds => [.. _selected];

    /// <summary>只在目前勾選的來源中保留這些來源，不會擴張。</summary>
    internal void Narrow(IReadOnlyList<int> ids) => Apply(_selected.Intersect(ids));

    /// <summary>還原 <see cref="SelectedIds"/> 的快照。</summary>
    internal void Restore(IReadOnlyList<int> ids) => Apply(ids);

    internal SourceInfo Info(int sourceId) => _infos[sourceId];

    private static SourceAttribution Normalize(SourceAttribution value) => value with
    {
        Environment = SourceNames.Clean(value.Environment),
        Host = SourceNames.Clean(value.Host),
        Site = SourceNames.Clean(value.Site),
    };

    private static string? NameAt(SourceAttribution value, SourceLevel level) => level switch
    {
        SourceLevel.Environment => value.Environment,
        SourceLevel.Host => value.Host,
        _ => value.Site,
    };

    private static (string?, string?) HostKey(SourceAttribution value) =>
        (value.Environment?.ToUpperInvariant(), value.Host?.ToUpperInvariant());

    private static (string?, string?, string?) SiteKey(SourceAttribution value) =>
        (value.Environment?.ToUpperInvariant(), value.Host?.ToUpperInvariant(), value.Site?.ToUpperInvariant());

    private static int Count<TKey>(
        IEnumerable<SourceSummary> sources, Func<SourceSummary, bool> isNamed, Func<SourceAttribution, TKey> key) =>
        sources.Where(isNamed).Select(s => key(s.Attribution)).Distinct().Count();

    private IReadOnlyList<SourceNode> Branches(IReadOnlyList<SourceSummary> sources, SourceLevel level)
    {
        if (level == SourceLevel.File)
        {
            var duplicates = sources.GroupBy(s => s.DisplayName, Names).Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet(Names);
            return [.. sources.Select(s => Leaf(s, duplicates.Contains(s.DisplayName)))];
        }

        var nodes = new List<SourceNode>();
        // 缺值與名稱恰為空白的情況已在 Normalize 合併，空字串不會與真實名稱相同。
        foreach (var group in sources.GroupBy(s => NameAt(s.Attribution, level) ?? "", Names))
        {
            IReadOnlyList<SourceSummary> members = [.. group];
            var name = group.Key.Length > 0 ? group.Key : level switch
            {
                SourceLevel.Environment => DisplayText.UnknownEnvironment,
                SourceLevel.Host => DisplayText.UnknownHost,
                _ => DisplayText.UnknownSite,
            };
            nodes.Add(new(level, name, Branches(members, level + 1), [.. members.Select(s => s.SourceId)], Toggle));
        }

        return nodes;
    }

    private SourceNode Leaf(SourceSummary source, bool isDuplicate)
    {
        var name = isDuplicate ? $"{source.DisplayName} ({_byId[source.SourceId].Number})" : source.DisplayName;
        _infos[source.SourceId] = new(source, name);
        return new(SourceLevel.File, name, [], [source.SourceId], Toggle);
    }

    /// <summary>預設展開到主機。只有一組主機時直接展開到檔案，避免多按三層。</summary>
    private static void Expand(SourceNode root)
    {
        var hosts = root.Children.SelectMany(e => e.Children).ToList();
        root.IsExpanded = true;
        root.IsSelected = true;
        foreach (var environment in root.Children)
        {
            environment.IsExpanded = true;
        }

        foreach (var host in hosts)
        {
            host.IsExpanded = true;
            foreach (var site in host.Children)
            {
                site.IsExpanded = hosts.Count == 1;
            }
        }
    }

    private void Toggle(SourceNode node) =>
        Apply(node.IsChecked == true ? _selected.Except(node.Ids) : _selected.Union(node.Ids));

    private void Apply(IEnumerable<int> ids)
    {
        _selected = [.. ids];
        Root.Refresh(_selected);
        Scope = _selected.Count == _sources.Count ? SourceScope.All : SourceScope.Of(_selected);

        List<SourceSummary> selected = [.. _sources.Where(s => _selected.Contains(s.SourceId))];
        RequestCount = selected.Sum(s => s.RequestCount);
        IssueCount = selected.Sum(s => s.IssueCount);
        var chips = new List<SourceChip>();
        if (!Scope.IsAll)
        {
            AddChips(Root, [], chips);
        }

        Chips = chips;
        var unknown = selected.Count(s => s.Attribution.Host is null);
        SummaryText =
            $"已選 {Count(selected, s => s.Attribution.Host is not null, HostKey)} / {HostTotal} 台主機　"
            + $"{Count(selected, s => s.Attribution.Site is not null, SiteKey)} 個站台　"
            + $"{selected.Count} / {_sources.Count} 個檔案"
            + (unknown > 0 ? $"　未指定主機 {unknown} 檔" : "");

        Raise(nameof(Scope), nameof(RequestCount), nameof(IssueCount), nameof(Chips), nameof(ScopeText), nameof(SummaryText));
        ClearFilterCommand.Refresh();
        Changed?.Invoke();
    }

    /// <summary>整台主機合併為一個標籤，部分勾選時往下顯示站台或檔案。</summary>
    private void AddChips(SourceNode node, IReadOnlyList<string> path, List<SourceChip> chips)
    {
        if (node.IsChecked == false)
        {
            return;
        }

        if (node.Level >= SourceLevel.Host && node.IsChecked == true)
        {
            var names = path.Append(node.Name);
            if (!_hostsInSeveralEnvironments.Contains(_byId[node.Ids[0]].Attribution.Host ?? ""))
            {
                names = names.Skip(1);
            }

            chips.Add(new(string.Join(" / ", names), () => Apply(_selected.Except(node.Ids))));
            return;
        }

        IReadOnlyList<string> next = node.Level == SourceLevel.All ? path : [.. path, node.Name];
        foreach (var child in node.Children)
        {
            AddChips(child, next, chips);
        }
    }
}
