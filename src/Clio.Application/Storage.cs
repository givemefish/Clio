namespace Clio.Application;

/// <summary>
/// 儲存工作階段。每個工作階段各自獨立，放棄或釋放其中一個不影響其他工作階段。
/// 釋放整個儲存層時，會取消進行中的工作並清理所有暫存。
/// </summary>
public interface ISessionStore : IAsyncDisposable
{
    /// <summary>
    /// 建立新的暫存工作階段。完成寫入前無法查詢。
    /// </summary>
    /// <param name="sources">已確認的來源。ID 與順序各自不可重複。<see cref="LogSource.FullPath"/> 與 <see cref="LogSource.PreviewPath"/> 不會寫入。</param>
    /// <param name="cancellationToken">取消建立。</param>
    /// <exception cref="StorageException">無法建立暫存。</exception>
    Task<ISessionWriter> BeginAsync(IReadOnlyList<LogSource> sources, CancellationToken cancellationToken);

    /// <summary>
    /// 取消此工作階段仍在執行的查詢，待其結束後關閉資料庫並刪除暫存。不存在或已釋放時不做任何事。
    /// </summary>
    Task ReleaseAsync(SessionId session);

    /// <summary>本次執行建立、但無法刪除的暫存目錄。下一次釋放時會再試。</summary>
    IReadOnlyList<string> UncleanedDirectories { get; }
}

/// <summary>
/// 單一寫入者，操作必須依序等待。<see cref="CompleteAsync"/> 成功前釋放即放棄整個工作階段並清理暫存，
/// 成功後釋放則不影響結果，改由 <see cref="ISessionStore.ReleaseAsync"/> 結束。
/// 任何操作失敗或取消後只能釋放，不能繼續寫入。
/// </summary>
public interface ISessionWriter : IAsyncDisposable
{
    /// <summary>寫入的每一筆 <see cref="EntryKey.Session"/> 都必須是此值。</summary>
    SessionId Id { get; }

    /// <summary>
    /// 寫入一批，整批成功或整批不寫入。呼叫端須先套用遮罩。工作結束後才可寫入下一批，由此限制未寫入的資料量。
    /// </summary>
    /// <exception cref="ArgumentException">鍵不屬於此工作階段、來源不存在或行號小於 1。</exception>
    /// <exception cref="StorageException">無法寫入暫存。</exception>
    Task WriteAsync(
        IReadOnlyList<RequestDetail> requests, IReadOnlyList<IssueSummary> issues, CancellationToken cancellationToken);

    /// <summary>
    /// 核對筆數與識別後結束寫入，之後即可查詢。呼叫端發布前若收到取消，以 <see cref="ISessionStore.ReleaseAsync"/> 放棄結果。
    /// </summary>
    /// <param name="finalAttributions">讀完整檔後才確定的歸屬，以來源 ID 對應。未列出的來源沿用開始時的歸屬。</param>
    /// <param name="cancellationToken">取消結束寫入。</param>
    /// <exception cref="ArgumentException">歸屬中的來源不存在。</exception>
    /// <exception cref="StorageException">寫入失敗、筆數不符，或同一來源的行號重複。</exception>
    Task<SessionSummary> CompleteAsync(
        IReadOnlyDictionary<int, SourceAttribution> finalAttributions, CancellationToken cancellationToken);
}

/// <summary>儲存層無法完成操作。訊息不含 SQL、路徑或資料內容，細節只在 <see cref="Exception.InnerException"/>。</summary>
public sealed class StorageException(ImportFailureReason reason, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary><see cref="ImportFailureReason.DiskFull"/> 或 <see cref="ImportFailureReason.StorageFailure"/>。</summary>
    public ImportFailureReason Reason { get; } = reason;
}
