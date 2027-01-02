using System.Diagnostics.CodeAnalysis;

namespace Clio.Application;

/// <summary>匯出格式。</summary>
public enum ExportFormat
{
    Csv,
    Json,
    Xlsx,
}

/// <summary>固定排序，由資料集決定，不能自訂。</summary>
public enum ExportOrder
{
    /// <summary>UTC 時間升冪，缺時排在最後，同時刻再依來源順序與實體行號。</summary>
    TimeThenSource,

    /// <summary>來源順序與實體行號。</summary>
    SourceThenLine,
}

/// <summary>匯出的資料集與範圍。請求與解析問題分開，一次只能選一種。</summary>
public abstract record ExportScope
{
    private ExportScope()
    {
    }

    public abstract SessionId Session { get; }

    public abstract SourceScope Sources { get; }

    public abstract ExportOrder Order { get; }

    /// <summary>這個資料集可以選擇的全部欄位，順序即輸出順序。</summary>
    public abstract IReadOnlyList<ExportColumn> AvailableColumns { get; }

    /// <summary>符合 003 分析條件的請求。</summary>
    public static ExportScope Requests(AnalysisCriteria criteria) => new RequestScope(criteria);

    /// <summary>未開啟分析時，所選來源的全部請求。</summary>
    public static ExportScope Requests(SessionId session, SourceScope sources) =>
        new RequestScope(new(new(new(session, sources, UriFilter.Any), null), StatusFilter.Any));

    /// <summary>解析問題只受來源範圍影響，因此不接受時段、URL 與狀態條件。</summary>
    public static ExportScope Issues(SessionId session, SourceScope sources) => new IssueScope(session, sources);

    public sealed record RequestScope : ExportScope
    {
        internal RequestScope(AnalysisCriteria criteria)
        {
            ArgumentNullException.ThrowIfNull(criteria);
            Criteria = criteria;
        }

        public AnalysisCriteria Criteria { get; }

        public override SessionId Session => Criteria.Baseline.Background.Session;

        public override SourceScope Sources => Criteria.Baseline.Background.Sources;

        public override ExportOrder Order => ExportOrder.TimeThenSource;

        public override IReadOnlyList<ExportColumn> AvailableColumns => ExportColumn.ForRequests;
    }

    public sealed record IssueScope : ExportScope
    {
        internal IssueScope(SessionId session, SourceScope sources)
        {
            ArgumentNullException.ThrowIfNull(sources);
            (Session, Sources) = (session, sources);
        }

        public override SessionId Session { get; }

        public override SourceScope Sources { get; }

        public override ExportOrder Order => ExportOrder.SourceThenLine;

        public override IReadOnlyList<ExportColumn> AvailableColumns => ExportColumn.ForIssues;
    }
}

/// <summary>拒絕匯出要求的原因。</summary>
public enum ExportRequestError
{
    /// <summary>沒有指定工作階段。</summary>
    SessionMissing,

    /// <summary>不支援的格式。</summary>
    UnknownFormat,

    /// <summary>沒有選取任何欄位。</summary>
    NoFields,

    /// <summary>同一欄位選取多次。</summary>
    DuplicateField,

    /// <summary>欄位不屬於這個資料集。</summary>
    FieldNotAvailable,
}

/// <summary>
/// 已驗證的匯出要求。建立後不會改變，預覽與實際輸出使用同一份。
/// 取消權杖隨每次呼叫傳入，不存放在要求中，因此取消後可用原要求重試。
/// </summary>
public sealed class ExportRequest
{
    private ExportRequest(ExportScope scope, IReadOnlyList<ExportColumn> columns, ExportFormat format) =>
        (Scope, Columns, Format) = (scope, columns, format);

    public ExportScope Scope { get; }

    /// <summary>選取的欄位，一律依 <see cref="ExportScope.AvailableColumns"/> 的順序排列，無法改寫。</summary>
    public IReadOnlyList<ExportColumn> Columns { get; }

    public ExportFormat Format { get; }

    /// <summary>空的來源集合是有效要求，結果為 0 筆，不會擴張成全部來源。</summary>
    public static bool TryCreate(
        ExportScope scope, IEnumerable<ExportField> fields, ExportFormat format,
        [NotNullWhen(true)] out ExportRequest? request, [NotNullWhen(false)] out ExportRequestError? error)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(fields);
        ExportField[] selected = [.. fields];
        var available = scope.AvailableColumns;
        error = scope.Session == default ? ExportRequestError.SessionMissing
            : !Enum.IsDefined(format) ? ExportRequestError.UnknownFormat
            : selected.Length == 0 ? ExportRequestError.NoFields
            : selected.Distinct().Count() != selected.Length ? ExportRequestError.DuplicateField
            : selected.Any(f => available.All(c => c.Field != f)) ? ExportRequestError.FieldNotAvailable
            : null;
        request = error is null
            ? new(scope, Array.AsReadOnly([.. available.Where(c => selected.Contains(c.Field))]), format)
            : null;
        return request is not null;
    }
}

/// <summary>有界預覽。</summary>
/// <param name="MatchCount">符合範圍的全部筆數，不是預覽列數。</param>
/// <param name="Rows">依固定排序的前幾筆，值的順序與 <see cref="ExportRequest.Columns"/> 相同。</param>
public sealed record ExportPreview(long MatchCount, IReadOnlyList<ExportRow> Rows)
{
    /// <summary>一次預覽的列數上限。</summary>
    public const int MaxRows = 100;
}

/// <summary>讀取匯出資料。實作不可阻塞呼叫端的執行緒。</summary>
public interface IExportQueryService
{
    /// <param name="request">匯出要求。</param>
    /// <param name="maxRows">1 至 <see cref="ExportPreview.MaxRows"/>。</param>
    /// <param name="cancellationToken">取消預覽。</param>
    /// <exception cref="InvalidOperationException">工作階段不存在、尚未完成或已釋放。</exception>
    /// <exception cref="OperationCanceledException">呼叫端取消，或讀取期間工作階段開始釋放。</exception>
    /// <exception cref="StorageException">暫存無法讀取。</exception>
    Task<ExportPreview> GetPreviewAsync(ExportRequest request, int maxRows, CancellationToken cancellationToken);

    /// <summary>
    /// 依固定排序分批讀取全部符合列，每列恰好一次。列數與 <see cref="ExportPreview.MatchCount"/> 相同，
    /// 投影與預覽相同。呼叫端取得下一批後才繼續讀取，因此不累積結果。
    /// </summary>
    /// <param name="request">匯出要求。</param>
    /// <param name="cancellationToken">取消讀取。</param>
    /// <exception cref="InvalidOperationException">呼叫時工作階段不存在、尚未完成或已釋放。</exception>
    /// <exception cref="OperationCanceledException">呼叫端取消，或讀取開始後工作階段釋放，包含兩批之間。</exception>
    /// <exception cref="StorageException">暫存無法讀取。</exception>
    IAsyncEnumerable<IReadOnlyList<ExportRow>> ReadAsync(ExportRequest request, CancellationToken cancellationToken);
}
