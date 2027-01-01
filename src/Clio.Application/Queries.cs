namespace Clio.Application;

/// <summary>一筆請求或問題的識別。行號是從 1 開始的實體行號。</summary>
public readonly record struct EntryKey(SessionId Session, int SourceId, long LineNumber);

/// <summary>分頁條件。</summary>
/// <param name="Session">要查詢的工作階段。</param>
/// <param name="SourceId"><see langword="null"/> 代表全部來源。</param>
/// <param name="PageNumber">從 1 開始。</param>
/// <param name="PageSize">每頁筆數。</param>
public sealed record PageQuery(SessionId Session, int? SourceId, int PageNumber, int PageSize);

/// <summary>一頁資料，依來源順序、實體行號排列。</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, long TotalCount);

/// <summary>清單所需的請求欄位。未記錄的值為 <see langword="null"/>，與 0 不同。</summary>
public sealed record RequestSummary(
    EntryKey Key,
    DateTimeOffset? TimeUtc,
    string? Method,
    string? UriStem,
    int? Status,
    long? TimeTakenMilliseconds);

/// <summary>依原始順序排列的欄位。</summary>
/// <param name="Name">欄名。</param>
/// <param name="Value">未解碼的原始值，保留 <c>-</c>。已遮罩時為 <see langword="null"/>，原值不會離開儲存層。</param>
public sealed record RawField(string Name, string? Value);

/// <summary>選取一筆時才讀取的明細。</summary>
public sealed record RequestDetail(
    RequestSummary Summary,
    int? SubStatus,
    long? Win32Status,
    string? ClientIp,
    long? BytesSent,
    long? BytesReceived,
    IReadOnlyList<RawField> Fields);

/// <summary>解析問題的類別，與 Task 001 的錯誤類別一一對應。</summary>
public enum IssueKind
{
    MissingFieldsDirective,
    InvalidFieldsDirective,
    FieldCountMismatch,
    InvalidNumber,
    InvalidDateTime,
    LineTooLong,
}

/// <summary>解析問題。只有位置、類別與欄名，不含損壞列的內容。</summary>
public sealed record IssueSummary(EntryKey Key, IssueKind Kind, string? FieldName);

/// <summary>查詢已發布的工作階段。實作不可阻塞呼叫端的執行緒。</summary>
public interface ILogQueryService
{
    Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken);

    Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken);

    /// <summary>查無資料時傳回 <see langword="null"/>。</summary>
    Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken);
}
