namespace Clio.Application;

/// <summary>一次成功匯入的識別。</summary>
public readonly record struct SessionId(Guid Value);

/// <summary>一個來源的最終歸屬與兩類筆數。</summary>
public sealed record SourceSummary(
    int SourceId, string DisplayName, SourceAttribution Attribution, long RequestCount, long IssueCount);

/// <summary>已發布的匯入結果，來源依匯入順序排列。</summary>
public sealed record SessionSummary(SessionId Id, IReadOnlyList<SourceSummary> Sources)
{
    /// <summary>這次匯入採用的可信代理設定。與目前設定不同時，需重新匯入才會套用新設定。</summary>
    public ProxySettings ProxySettings { get; init; } = ProxySettings.Empty;

    /// <summary>這次匯入採用的 <see cref="IDeviceDetector.RulesVersion"/>。沒有判讀裝置時為 0。</summary>
    public int DeviceRulesVersion { get; init; }
}

/// <summary>把資料夾對應到固定歸屬的本機規則。</summary>
/// <param name="Folder"><see cref="LogSource.Folder"/>，比對時不分大小寫。</param>
/// <param name="Environment">環境。</param>
/// <param name="Host">主機。</param>
/// <param name="Site">站台。</param>
public sealed record FolderRule(string Folder, string? Environment, string? Host, string? Site);

/// <summary>把 <c>s-ip</c> 對應到主機的本機規則。</summary>
public sealed record ServerIpRule(string Address, string Host);

/// <summary>使用者儲存的本機規則。</summary>
public sealed record SourceRules(IReadOnlyList<FolderRule> Folders, IReadOnlyList<ServerIpRule> ServerIps)
{
    public static readonly SourceRules Empty = new([], []);

    public bool IsEmpty => Folders.Count == 0 && ServerIps.Count == 0;
}

/// <summary>保存本機規則。同一資料夾或同一 IP 只保留一條，比對時不分大小寫。無法存取時擲出例外，不影響其他功能。</summary>
public interface ISourceRuleStore
{
    Task<SourceRules> LoadAsync(CancellationToken cancellationToken);

    /// <summary>加入規則，取代相同資料夾或 IP 的舊規則。全部成功或維持原狀。</summary>
    Task SaveAsync(SourceRules rules, CancellationToken cancellationToken);

    /// <summary>移除相同資料夾或 IP 的規則。不存在時不做任何事。</summary>
    Task RemoveAsync(SourceRules rules, CancellationToken cancellationToken);
}

/// <summary>使用者確認後的匯入內容。</summary>
/// <param name="Sources">已確認歸屬的來源快照。</param>
/// <param name="RulesToSave">使用者明確選擇儲存的規則。只有成功發布後才寫入，取消或失敗時不寫入。</param>
public sealed record ImportRequest(IReadOnlyList<LogSource> Sources, IReadOnlyList<FolderRule> RulesToSave)
{
    /// <summary>使用者明確選擇儲存的 IP 對照，時機與 <see cref="RulesToSave"/> 相同。</summary>
    public IReadOnlyList<ServerIpRule> ServerIpRulesToSave { get; init; } = [];

    /// <summary>準備來源時採用的規則。匯入沿用同一份，核對預覽範圍之外的內容。</summary>
    public SourceRules Rules { get; init; } = SourceRules.Empty;

    /// <summary>可信代理設定的快照。匯入期間固定，之後的變更只影響下一次匯入。</summary>
    public ProxySettings ProxySettings { get; init; } = ProxySettings.Empty;
}

/// <summary>匯入進度。筆數為目前累計，進度按已完成的檔案數計算。</summary>
public sealed record ImportProgress(string CurrentFile, int CompletedFiles, int TotalFiles, long RequestCount, long IssueCount);

/// <summary>匯入失敗的原因。畫面依此顯示文字，例外訊息不會送到介面。</summary>
public enum ImportFailureReason
{
    Unknown,
    FileNotFound,
    AccessDenied,
    FileInUse,

    /// <summary>其他讀取錯誤，例如網路中斷。</summary>
    ReadFailure,
    DiskFull,
    StorageFailure,
}

/// <summary>匯入的三種結果。</summary>
public abstract record ImportOutcome
{
    private ImportOutcome()
    {
    }

    /// <summary>全部寫入並發布。</summary>
    public sealed record Completed(SessionSummary Session) : ImportOutcome
    {
        /// <summary>主機、站台、衝突標記或站台是否套用規則與使用者確認時不同的來源 ID，依匯入順序排列。</summary>
        public IReadOnlyList<int> ChangedSources { get; init; } = [];

        /// <summary>規則未能儲存。匯入結果不受影響。</summary>
        public bool RulesNotSaved { get; init; }
    }

    /// <summary>已取消，暫存資源也已釋放。</summary>
    public sealed record Canceled : ImportOutcome;

    /// <summary>已放棄本次匯入，暫存資源也已釋放。</summary>
    /// <param name="Reason">可操作的原因。</param>
    /// <param name="FileName">失敗的檔案顯示名稱。與單一檔案無關時為 <see langword="null"/>。</param>
    public sealed record Failed(ImportFailureReason Reason, string? FileName) : ImportOutcome;
}

/// <summary>匯入一批來源。</summary>
public interface IImportService
{
    /// <summary>
    /// 在背景匯入，不可阻塞呼叫端的執行緒。資源釋放後工作才結束，呼叫端以此判斷何時能再次匯入。
    /// 發布後才收到的取消不生效，仍傳回 <see cref="ImportOutcome.Completed"/>。
    /// 取消或失敗不影響先前工作階段的查詢。
    /// </summary>
    Task<ImportOutcome> ImportAsync(
        ImportRequest request,
        IProgress<ImportProgress> progress,
        CancellationToken cancellationToken);
}
