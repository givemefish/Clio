using Clio.Application;

namespace Clio.Presentation;

// 以下型別的 ToString 是輔助技術讀出的項目名稱。
public sealed record SkippedItem(string Name, string Reason)
{
    public override string ToString() => $"{Name}：{Reason}";
}

/// <summary>將儲存或已儲存的一條規則。</summary>
public sealed class RuleItem
{
    private readonly string _name;

    internal RuleItem(FolderRule rule, Action remove)
    {
        Rule = new([rule], []);
        _name = rule.Folder;
        Text = $"{rule.Folder}：{rule.Environment ?? DisplayText.UnknownEnvironment} / {rule.Host ?? DisplayText.UnknownHost} / {rule.Site ?? DisplayText.UnknownSite}";
        RemoveCommand = new(remove);
    }

    internal RuleItem(ServerIpRule rule, Action remove)
    {
        Rule = new([], [rule]);
        _name = $"伺服器 IP {rule.Address}";
        Text = $"{_name}：{rule.Host}";
        RemoveCommand = new(remove);
    }

    /// <summary>只含這一條。</summary>
    internal SourceRules Rule { get; }

    public string Text { get; }

    public override string ToString() => Text;

    public string RemoveText => $"移除規則 {_name}";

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

    public string Site { get => _site ?? Estimated.Site ?? ""; set => Edit(ref _site, value); }

    /// <summary>已知的衝突。關閉自動辨識不會重新判斷，因此沿用先前的結果。</summary>
    public bool HasConflict => _hasConflict;

    /// <summary>預覽範圍內有多個站台名稱。</summary>
    public bool HasSiteConflict => _source.Attribution.HasSiteConflict;

    public string Evidence => !_detectHosts && _host is null
        ? DisplayText.WithSite("未啟用", Attribution)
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
        HasConflict,
        HasSiteConflict,
        _site is null && Estimated.IsFromRule);

    /// <summary>未手動指定時的站台。主機修改後可能改為符合或不再符合已儲存的規則。</summary>
    private (string? Site, bool IsFromRule) Estimated => _source.SiteCandidates is { } candidates
        ? candidates.Resolve(SourceSelectionViewModel.Clean(Host), _host is not null, _hasConflict)
        : (_source.Attribution.Site, _source.Attribution.IsSiteFromRule);

    internal LogSource Confirmed => _source with { Attribution = Attribution, IsSiteManual = _site is not null };

    /// <summary>手動指定主機且預覽只有一個 <c>s-ip</c> 時，可建立 IP 對照。</summary>
    internal bool IsHostEdited => _host is not null;

    internal string? ServerIp => _source.ServerIp;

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
    private readonly ISourceRuleStore? _ruleStore;
    private readonly Dictionary<string, PreparedSourceViewModel> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removedRules = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource _updating = new();
    private SourceRules _rulesInUse = SourceRules.Empty;
    private string? _savedRulesProblem;
    private bool _recursive;
    private bool _detectHosts;
    private bool _saveRules;
    private bool _isUpdating;
    private bool _updateFailed;
    private IReadOnlyList<PreparedSourceViewModel> _rows = [];
    private IReadOnlyList<SkippedItem> _skipped = [];

    internal PreparationViewModel(
        ISourcePreparer preparer, SourceRequest request, SourcePreparation preparation, bool replacesResults, Action stateChanged,
        ISourceRuleStore? ruleStore = null)
    {
        _ruleStore = ruleStore;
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
            var text = Describe(_rows.Where(r => r.HasConflict), a => a.Host, "主機")
                + Describe(_rows.Where(r => r.HasSiteConflict), a => a.Site, "站台");
            return text.Length == 0 ? null : text;

            static string Describe(IEnumerable<PreparedSourceViewModel> rows, Func<SourceAttribution, string?> value, string kind)
            {
                var conflicts = rows.ToList();
                var open = conflicts.Count(r => value(r.Attribution) is null);
                var resolved = conflicts.Count - open;
                return (open > 0 ? $"{open} 個檔案的{kind}名稱互相衝突，目前未指定{kind}。可在{kind}欄輸入正確名稱。" : "")
                    + (resolved > 0 ? $"{resolved} 個檔案的{kind}名稱互相衝突，已採用手動指定的{kind}。" : "");
            }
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
        ?
        [
            .. CandidateRules().Select(rule => new RuleItem(rule, () => Exclude(rule.Folder))),
            .. CandidateServerIps().Select(rule => new RuleItem(rule, () => Exclude(rule.Address))),
        ]
        : [];

    /// <summary>先前儲存、這次已參與辨識的規則。移除立即生效，並重新辨識。</summary>
    public IReadOnlyList<RuleItem> SavedRules =>
    [
        .. _rulesInUse.Folders.Select(rule => new RuleItem(rule, () => _ = RemoveSavedAsync(new([rule], [])))),
        .. _rulesInUse.ServerIps.Select(rule => new RuleItem(rule, () => _ = RemoveSavedAsync(new([], [rule])))),
    ];

    public bool HasSavedRules => !_rulesInUse.IsEmpty;

    public string SavedRulesTitle => $"已儲存的規則（{_rulesInUse.Folders.Count + _rulesInUse.ServerIps.Count}）";

    /// <summary>無法讀取或移除已儲存規則時的說明。</summary>
    public string? SavedRulesProblem
    {
        get => _savedRulesProblem;
        private set
        {
            if (Set(ref _savedRulesProblem, value))
            {
                Raise(nameof(HasSavedRulesProblem));
            }
        }
    }

    public bool HasSavedRulesProblem => _savedRulesProblem is not null;

    public string RulesText => Rules.Count > 0
        ? $"匯入成功後儲存 {Rules.Count} 條本機規則"
        : "沒有要儲存的規則。修改名稱後，同一資料夾內檔案的環境、主機與站台一致時才會列出。";

    public bool UpdateFailed { get => _updateFailed; private set => Set(ref _updateFailed, value); }

    public RelayCommand RetryCommand { get; }

    internal bool CanStart => !_isUpdating && !_updateFailed && _rows.Count > 0;

    internal ImportRequest CreateRequest()
    {
        var toSave = Rules;
        return new([.. _rows.Select(r => r.Confirmed)], [.. toSave.SelectMany(r => r.Rule.Folders)])
        {
            ServerIpRulesToSave = [.. toSave.SelectMany(r => r.Rule.ServerIps)],
            Rules = _rulesInUse,
        };
    }

    /// <summary>離開確認畫面時停止尚未完成的辨識。</summary>
    internal void Cancel() => _updating.Cancel();

    private void Exclude(string key)
    {
        _removedRules.Add(key);
        RaiseRules();
    }

    private async Task RemoveSavedAsync(SourceRules rule)
    {
        try
        {
            await _ruleStore!.RemoveAsync(rule, CancellationToken.None);
        }
        catch (Exception)
        {
            SavedRulesProblem = "無法移除規則，請稍後再試。";
            return;
        }

        await UpdateAsync();
    }

    private async Task UpdateAsync()
    {
        // 權杖來源同時代表「目前這次辨識」，較早的結果一律捨棄。
        _updating.Cancel();
        var current = _updating = new();
        _isUpdating = true;
        UpdateFailed = false;
        _stateChanged();
        try
        {
            var result = await _preparer.PrepareAsync(new(_paths, _recursive, _detectHosts), current.Token);
            if (current == _updating && !current.IsCancellationRequested)
            {
                Show(result);
            }
        }
        catch (Exception)
        {
            if (current == _updating && !current.IsCancellationRequested)
            {
                UpdateFailed = true;
            }
        }

        if (current == _updating)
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

        _rulesInUse = preparation.Rules;
        SavedRulesProblem = preparation.RulesUnavailable ? "無法讀取已儲存的規則，這次未套用。" : null;
        Raise(nameof(SavedRules), nameof(HasSavedRules), nameof(SavedRulesTitle));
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

    /// <summary>手動指定的主機可對應到 IP。同一 IP 的檔案主機不一致時不列出。</summary>
    private IEnumerable<ServerIpRule> CandidateServerIps() => _rows
        .Where(r => r.ServerIp is not null)
        .GroupBy(r => r.ServerIp!, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Any(r => r.IsHostEdited) && !_removedRules.Contains(g.Key))
        .Select(g => g.Select(r => r.Attribution.Host).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [{ } host]
            ? new ServerIpRule(g.Key, host)
            : null)
        .OfType<ServerIpRule>();
}
