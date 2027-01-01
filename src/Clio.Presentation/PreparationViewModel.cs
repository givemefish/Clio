using Clio.Application;

namespace Clio.Presentation;

// 以下型別的 ToString 是輔助技術讀出的項目名稱。
public sealed record SkippedItem(string Name, string Reason)
{
    public override string ToString() => $"{Name}：{Reason}";
}

/// <summary>將儲存的規則。移除後本次不會儲存。</summary>
public sealed class RuleItem
{
    internal RuleItem(FolderRule rule, Action remove)
    {
        Rule = rule;
        RemoveCommand = new(remove);
    }

    internal FolderRule Rule { get; }

    public string Text =>
        $"{Rule.Folder}：{Rule.Environment ?? DisplayText.UnknownEnvironment} / {Rule.Host ?? DisplayText.UnknownHost} / {Rule.Site ?? DisplayText.UnknownSite}";

    public override string ToString() => Text;

    public string RemoveText => $"移除規則 {Rule.Folder}";

    public RelayCommand RemoveCommand { get; }
}

/// <summary>確認表格的一列。使用者改過的欄位優先於推估值，清空也算手動指定。</summary>
public sealed class PreparedSourceViewModel : ObservableObject
{
    private readonly Action _edited;
    private LogSource _source;
    private bool _detectHosts;
    private bool _hasConflict;
    private string? _environment;
    private string? _host;
    private string? _site;

    internal PreparedSourceViewModel(LogSource source, bool detectHosts, Action edited)
    {
        _source = source;
        _detectHosts = detectHosts;
        _hasConflict = source.Attribution.HasConflict;
        _edited = edited;
    }

    internal string Folder => _source.Folder;

    public string Path => _source.PreviewPath;

    public string Environment { get => _environment ?? _source.Attribution.Environment ?? ""; set => Edit(ref _environment, value); }

    public string Host { get => _host ?? _source.Attribution.Host ?? ""; set => Edit(ref _host, value); }

    public string Site { get => _site ?? _source.Attribution.Site ?? ""; set => Edit(ref _site, value); }

    /// <summary>已知的衝突。關閉自動辨識不會重新判斷，因此沿用先前的結果。</summary>
    public bool HasConflict => _hasConflict;

    public string Evidence => !_detectHosts && _host is null
        ? DisplayText.WithConflict("未啟用", _hasConflict)
        : DisplayText.Evidence(Attribution);

    public override string ToString() => Path;

    public string EnvironmentLabel => $"環境，{Path}";

    public string HostLabel => $"主機，{Path}";

    public string SiteLabel => $"站台，{Path}";

    internal bool IsEdited => _environment is not null || _host is not null || _site is not null;

    internal SourceAttribution Attribution => new(
        SourceSelectionViewModel.Clean(Environment),
        SourceSelectionViewModel.Clean(Host),
        SourceSelectionViewModel.Clean(Site),
        _host is null ? _source.Attribution.Evidence : HostEvidence.Manual,
        HasConflict);

    internal LogSource Confirmed => _source with { Attribution = Attribution };

    /// <summary>重新計算後更新推估值，保留手動值。</summary>
    internal void Update(LogSource source, bool detectHosts)
    {
        _source = source;
        _detectHosts = detectHosts;
        _hasConflict = source.Attribution.HasConflict || (!detectHosts && _hasConflict);
        Raise(nameof(Environment), nameof(Host), nameof(Site), nameof(HasConflict), nameof(Evidence));
    }

    private void Edit(ref string? field, string value)
    {
        if (Set(ref field, value))
        {
            Raise(nameof(Environment), nameof(Host), nameof(Site), nameof(Evidence));
            _edited();
        }
    }
}

/// <summary>匯入前的確認清單。返回或重新選檔時整份捨棄。</summary>
public sealed class PreparationViewModel : ObservableObject
{
    private readonly ISourcePreparer _preparer;
    private readonly IReadOnlyList<string> _paths;
    private readonly Action _stateChanged;
    private readonly Dictionary<string, PreparedSourceViewModel> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removedRules = new(StringComparer.OrdinalIgnoreCase);

    private int _version;
    private bool _recursive;
    private bool _detectHosts;
    private bool _saveRules;
    private bool _isUpdating;
    private bool _updateFailed;
    private IReadOnlyList<PreparedSourceViewModel> _rows = [];
    private IReadOnlyList<SkippedItem> _skipped = [];

    internal PreparationViewModel(
        ISourcePreparer preparer, SourceRequest request, SourcePreparation preparation, bool replacesResults, Action stateChanged)
    {
        _preparer = preparer;
        _paths = request.Paths;
        _recursive = request.Recursive;
        _detectHosts = request.DetectHosts;
        _stateChanged = stateChanged;
        HasFolders = preparation.HasFolders;
        ReplacesResults = replacesResults;
        RetryCommand = new(() => _ = UpdateAsync(), () => _updateFailed);
        Show(preparation);
    }

    public IReadOnlyList<PreparedSourceViewModel> Rows { get => _rows; private set => Set(ref _rows, value); }

    public IReadOnlyList<SkippedItem> Skipped { get => _skipped; private set => Set(ref _skipped, value); }

    public bool HasSkipped => _skipped.Count > 0;

    public string SkippedTitle => $"略過 {_skipped.Count} 個項目";

    public string CountText => $"{_rows.Count} 個檔案";

    public bool IsEmpty => _rows.Count == 0;

    /// <summary>衝突檔案的處理狀況，沒有衝突時為 <see langword="null"/>。</summary>
    public string? ConflictText
    {
        get
        {
            var conflicts = _rows.Where(r => r.HasConflict).ToList();
            var open = conflicts.Count(r => r.Attribution.Host is null);
            var resolved = conflicts.Count - open;
            var text = (open > 0 ? $"{open} 個檔案的主機名稱互相衝突，目前未指定主機。可在主機欄輸入正確名稱。" : "")
                + (resolved > 0 ? $"{resolved} 個檔案的主機名稱互相衝突，已採用手動指定的主機。" : "");
            return text.Length == 0 ? null : text;
        }
    }

    public bool HasConflicts => ConflictText is not null;

    public bool ReplacesResults { get; }

    /// <summary>只有選取資料夾時才需要遞迴選項。</summary>
    public bool HasFolders { get; }

    public bool Recursive
    {
        get => _recursive;
        set
        {
            if (Set(ref _recursive, value))
            {
                _ = UpdateAsync();
            }
        }
    }

    public bool DetectHosts
    {
        get => _detectHosts;
        set
        {
            if (Set(ref _detectHosts, value))
            {
                _ = UpdateAsync();
            }
        }
    }

    /// <summary>預設關閉。</summary>
    public bool SaveRules
    {
        get => _saveRules;
        set
        {
            if (Set(ref _saveRules, value))
            {
                // 重新勾選時再次列出先前移除的規則。
                _removedRules.Clear();
                RaiseRules();
            }
        }
    }

    /// <summary>勾選儲存後才列出的規則。由手動修改過的資料夾產生。</summary>
    public IReadOnlyList<RuleItem> Rules => _saveRules
        ? [.. CandidateRules().Select(rule => new RuleItem(rule, () =>
        {
            _removedRules.Add(rule.Folder);
            RaiseRules();
        }))]
        : [];

    public string RulesText => Rules.Count > 0
        ? $"匯入成功後儲存 {Rules.Count} 條本機規則"
        : "沒有要儲存的規則。修改名稱後，同一資料夾內檔案的環境、主機與站台一致時才會列出。";

    public bool UpdateFailed { get => _updateFailed; private set => Set(ref _updateFailed, value); }

    public RelayCommand RetryCommand { get; }

    internal bool CanStart => !_isUpdating && !_updateFailed && _rows.Count > 0;

    internal ImportRequest CreateRequest() =>
        new([.. _rows.Select(r => r.Confirmed)], [.. Rules.Select(r => r.Rule)]);

    private async Task UpdateAsync()
    {
        var version = ++_version;
        _isUpdating = true;
        UpdateFailed = false;
        _stateChanged();
        try
        {
            var result = await _preparer.PrepareAsync(new(_paths, _recursive, _detectHosts), CancellationToken.None);
            if (version == _version)
            {
                Show(result);
            }
        }
        catch (Exception)
        {
            if (version == _version)
            {
                UpdateFailed = true;
            }
        }

        if (version == _version)
        {
            _isUpdating = false;
            RetryCommand.Refresh();
            _stateChanged();
        }
    }

    private void Show(SourcePreparation preparation)
    {
        var rows = new List<PreparedSourceViewModel>();
        foreach (var source in preparation.Sources)
        {
            if (_known.TryGetValue(source.FullPath, out var row))
            {
                row.Update(source, _detectHosts);
            }
            else
            {
                // 保留暫時移出清單的列，重新勾選遞迴時手動值仍在。
                _known[source.FullPath] = row = new(source, _detectHosts, OnEdited);
            }

            rows.Add(row);
        }

        Rows = rows;
        Skipped = [.. preparation.Skipped.Select(s => new SkippedItem(s.DisplayName, DisplayText.Skip(s.Reason)))];
        Raise(nameof(HasSkipped), nameof(SkippedTitle), nameof(CountText), nameof(IsEmpty), nameof(HasConflicts), nameof(ConflictText));
        RaiseRules();
    }

    private void OnEdited()
    {
        Raise(nameof(ConflictText));
        RaiseRules();
    }

    private void RaiseRules() => Raise(nameof(Rules), nameof(RulesText));

    /// <summary>同一資料夾的檔案歸屬一致時才能以一條規則表示。名稱不分大小寫，採先出現的寫法。</summary>
    private IEnumerable<FolderRule> CandidateRules() => _rows
        .GroupBy(r => r.Folder, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Key.Length > 0 && g.Any(r => r.IsEdited) && !_removedRules.Contains(g.Key))
        .Select(g => g
            .Select(r => new FolderRule(g.Key, r.Attribution.Environment, r.Attribution.Host, r.Attribution.Site))
            .DistinctBy(r => (r.Environment?.ToUpperInvariant(), r.Host?.ToUpperInvariant(), r.Site?.ToUpperInvariant()))
            .ToList())
        .Where(rules => rules.Count == 1)
        .Select(rules => rules[0]);
}
