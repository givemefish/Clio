namespace Clio.Application;

/// <summary>一筆請求或問題的識別。行號是從 1 開始的實體行號。</summary>
public readonly record struct EntryKey(SessionId Session, int SourceId, long LineNumber);

/// <summary>
/// 查詢的來源範圍。全部、空集合與指定集合分開表示，空集合不會被當成全部。
/// </summary>
public sealed class SourceScope : IEquatable<SourceScope>
{
    /// <summary>工作階段的全部來源。</summary>
    public static readonly SourceScope All = new(null);

    /// <summary>沒有選取任何來源，結果必為 0 筆。</summary>
    public static readonly SourceScope None = new([]);

    private readonly int[]? _ids;

    private SourceScope(int[]? ids) => (_ids, Ids) = (ids, Array.AsReadOnly(ids ?? []));

    public bool IsAll => _ids is null;

    public bool IsNone => _ids is { Length: 0 };

    /// <summary>去重並由小到大排列的來源 ID，無法改寫。<see cref="IsAll"/> 時為空。</summary>
    public IReadOnlyList<int> Ids { get; }

    /// <summary>指定的來源集合。不屬於工作階段的 ID 查無資料，不會擴張範圍。</summary>
    public static SourceScope Of(IEnumerable<int> ids)
    {
        int[] distinct = [.. ids.Distinct().Order()];
        return distinct.Length == 0 ? None : new(distinct);
    }

    /// <summary>只保留目前範圍內的指定來源，例如套用一個分組。結果不會大於目前範圍。</summary>
    public SourceScope Narrow(IEnumerable<int> ids) => Of(ids.Where(Contains));

    public bool Contains(int sourceId) => _ids is null || Array.BinarySearch(_ids, sourceId) >= 0;

    public bool Equals(SourceScope? other) =>
        other is not null && IsAll == other.IsAll && Ids.SequenceEqual(other.Ids);

    public override bool Equals(object? obj) => Equals(obj as SourceScope);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsAll);
        foreach (var id in Ids)
        {
            hash.Add(id);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => IsAll ? "All" : $"[{string.Join(", ", Ids)}]";
}

/// <summary>分頁條件。</summary>
/// <param name="Session">要查詢的工作階段。</param>
/// <param name="Sources">來源範圍。</param>
/// <param name="PageNumber">從 1 開始。</param>
/// <param name="PageSize">每頁筆數。</param>
public sealed record PageQuery(SessionId Session, SourceScope Sources, int PageNumber, int PageSize);

/// <summary>一頁資料。先依範圍過濾並排序全部資料，再取出這一頁。</summary>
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
    IReadOnlyList<RawField> Fields)
{
    /// <summary>匯入時衍生的來源資訊。</summary>
    public RequestContext Context { get; init; } = RequestContext.None;
}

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
    /// <summary>依 UTC 時間升冪，缺時排在最後，同時刻再依來源順序與實體行號。</summary>
    Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken);

    /// <summary>依來源順序與實體行號。</summary>
    Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken);

    /// <summary>查無資料時傳回 <see langword="null"/>。</summary>
    Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken);
}
