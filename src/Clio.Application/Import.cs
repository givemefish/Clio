namespace Clio.Application;

/// <summary>一次成功匯入的識別。</summary>
public readonly record struct SessionId(Guid Value);

/// <summary>一個來源的最終歸屬與兩類筆數。</summary>
public sealed record SourceSummary(
    int SourceId, string DisplayName, SourceAttribution Attribution, long RequestCount, long IssueCount);

/// <summary>已發布的匯入結果，來源依匯入順序排列。</summary>
public sealed record SessionSummary(SessionId Id, IReadOnlyList<SourceSummary> Sources);

/// <summary>把資料夾對應到固定歸屬的本機規則。</summary>
/// <param name="Folder"><see cref="LogSource.Folder"/>，比對時不分大小寫。</param>
/// <param name="Environment">環境。</param>
/// <param name="Host">主機。</param>
/// <param name="Site">站台。</param>
public sealed record FolderRule(string Folder, string? Environment, string? Host, string? Site);

/// <summary>使用者確認後的匯入內容。</summary>
/// <param name="Sources">已確認歸屬的來源快照。</param>
/// <param name="RulesToSave">使用者明確選擇儲存的規則。只有成功發布後才寫入，取消或失敗時不寫入。</param>
public sealed record ImportRequest(IReadOnlyList<LogSource> Sources, IReadOnlyList<FolderRule> RulesToSave);

/// <summary>匯入進度。筆數為目前累計，進度按已完成的檔案數計算。</summary>
public sealed record ImportProgress(string CurrentFile, int CompletedFiles, int TotalFiles, long RequestCount, long IssueCount);

/// <summary>匯入失敗的原因。畫面依此顯示文字，例外訊息不會送到介面。</summary>
public enum ImportFailureReason
{
    Unknown,
    FileNotFound,
    AccessDenied,
    FileInUse,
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
    public sealed record Completed(SessionSummary Session) : ImportOutcome;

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
