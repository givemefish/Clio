namespace Clio.Application;

/// <summary>起點含、終點不含的 UTC 區間，以 ticks（100 奈秒）表示。必為正向且非空。</summary>
public sealed record UtcTickRange
{
    /// <summary>最大合法 ticks 加 1，只能作為終點。沒有對應的 <see cref="DateTime"/>。</summary>
    public const long MaxEnd = 3_155_378_976_000_000_000;

    /// <exception cref="ArgumentOutOfRangeException">超出合法時間、起訖倒置或相同。</exception>
    public UtcTickRange(long start, long end)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, MaxEnd);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, start);
        Start = start;
        End = end;
    }

    public long Start { get; }

    public long End { get; }

    public bool Contains(long ticks) => ticks >= Start && ticks < End;
}

/// <summary>URL 條件，以 <c>uri_stem</c> 原字串比對。區分大小寫，不解碼也不合併尾斜線。</summary>
public abstract record UriFilter
{
    /// <summary>不限，包含未記錄的請求。</summary>
    public static readonly UriFilter Any = new AnyUri();

    /// <summary>只取未記錄 URL 的請求。</summary>
    public static readonly UriFilter Missing = new MissingUri();

    private UriFilter()
    {
    }

    public static UriFilter Exactly(string value) => new ExactUri(value);

    public abstract bool Matches(string? uriStem);

    public sealed record AnyUri : UriFilter
    {
        internal AnyUri()
        {
        }

        public override bool Matches(string? uriStem) => true;
    }

    public sealed record MissingUri : UriFilter
    {
        internal MissingUri()
        {
        }

        public override bool Matches(string? uriStem) => uriStem is null;
    }

    public sealed record ExactUri : UriFilter
    {
        internal ExactUri(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            Value = value;
        }

        public string Value { get; }

        public override bool Matches(string? uriStem) => string.Equals(uriStem, Value, StringComparison.Ordinal);
    }
}

/// <summary>狀態條件，一次只能選一種。</summary>
public abstract record StatusFilter
{
    /// <summary>全部，包含未記錄的請求。</summary>
    public static readonly StatusFilter Any = new AnyStatus();

    /// <summary>只取未記錄狀態的請求。</summary>
    public static readonly StatusFilter Missing = new MissingStatus();

    private StatusFilter()
    {
    }

    /// <param name="leadingDigit">1 至 5，代表 1xx 至 5xx。</param>
    public static StatusFilter Class(int leadingDigit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(leadingDigit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(leadingDigit, 5);
        return new StatusRange(leadingDigit * 100, leadingDigit * 100 + 99);
    }

    /// <param name="status">100 至 999 的三位碼。</param>
    public static StatusFilter Code(int status)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(status, 100);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(status, 999);
        return new StatusRange(status, status);
    }

    public abstract bool Matches(int? status);

    public sealed record AnyStatus : StatusFilter
    {
        internal AnyStatus()
        {
        }

        public override bool Matches(int? status) => true;
    }

    public sealed record MissingStatus : StatusFilter
    {
        internal MissingStatus()
        {
        }

        public override bool Matches(int? status) => status is null;
    }

    /// <summary>首尾皆含。指定單一狀態碼時兩者相同。</summary>
    public sealed record StatusRange : StatusFilter
    {
        internal StatusRange(int first, int last) => (First, Last) = (first, last);

        public int First { get; }

        public int Last { get; }

        public override bool Matches(int? status) => status >= First && status <= Last;
    }
}

/// <summary>圖表背景：工作階段內符合來源與 URL 的請求，包含缺時的請求。</summary>
public sealed record AnalysisBackground(SessionId Session, SourceScope Sources, UriFilter Uri);

/// <summary>比較基準：背景加上已套用的時段。摘要與分組的比例都以此為分母。</summary>
/// <param name="Background">圖表背景。</param>
/// <param name="Period"><see langword="null"/> 代表不限，包含缺時的請求。指定時排除缺時的請求。</param>
public sealed record AnalysisBaseline(AnalysisBackground Background, UtcTickRange? Period);

/// <summary>符合請求：基準加上狀態條件。狀態條件不影響 5xx 比例。</summary>
public sealed record AnalysisCriteria(AnalysisBaseline Baseline, StatusFilter Status);

/// <summary>分組方式。</summary>
public enum GroupDimension
{
    Uri,

    /// <summary>環境與主機。</summary>
    Host,

    /// <summary>環境、主機與站台。</summary>
    Site,
}

/// <summary>
/// 分組排序，皆為降冪，未知比例置末。同值時依序比較基準筆數降冪、群組鍵升冪。
/// 來源群組的鍵序為 <see cref="SourceGroup.Order"/>，URL 為二進位字串序，缺值置末。
/// </summary>
public enum GroupSort
{
    ServerErrors,
    ErrorRate,
    Matches,
}

/// <summary>趨勢圖條件。圖顯示完整背景，因此不含選取的時段。</summary>
public sealed record TrendQuery(AnalysisBackground Background, StatusFilter Status);

/// <summary>分組頁條件。頁碼從 1 開始。</summary>
public sealed record GroupQuery(AnalysisCriteria Criteria, GroupDimension Dimension, GroupSort Sort, int PageNumber, int PageSize)
{
    public GroupDimension Dimension { get; } = Enum.IsDefined(Dimension) ? Dimension : throw new ArgumentOutOfRangeException(nameof(Dimension));

    public GroupSort Sort { get; } = Enum.IsDefined(Sort) ? Sort : throw new ArgumentOutOfRangeException(nameof(Sort));

    public int PageNumber { get; } = Positive.Check(PageNumber, nameof(PageNumber));

    public int PageSize { get; } = Positive.Check(PageSize, nameof(PageSize));
}

/// <summary>符合請求的分頁條件。頁碼從 1 開始。</summary>
public sealed record MatchQuery(AnalysisCriteria Criteria, int PageNumber, int PageSize)
{
    public int PageNumber { get; } = Positive.Check(PageNumber, nameof(PageNumber));

    public int PageSize { get; } = Positive.Check(PageSize, nameof(PageSize));
}

/// <summary>統計已發布的工作階段。實作不可阻塞呼叫端的執行緒，工作階段不存在時擲出 <see cref="InvalidOperationException"/>。</summary>
public interface IAnalysisQueryService
{
    Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken);

    Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken);

    /// <summary>列出基準內的每一組，包含符合筆數為 0 的組。</summary>
    Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken);

    /// <summary>排序與 <see cref="ILogQueryService.GetRequestsAsync"/> 相同。未設定條件時結果也相同。</summary>
    Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken);
}

internal static class Positive
{
    public static int Check(int value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, name);
        return value;
    }
}
