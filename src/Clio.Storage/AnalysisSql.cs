using Clio.Application;

namespace Clio.Storage;

/// <summary>
/// 統計查詢的 SQL。條件值一律以參數傳入，欄位、分組與排序只來自這裡的固定文字。
/// 摘要、趨勢、分組與符合請求共用同一份條件。
/// </summary>
internal sealed class AnalysisSql
{
    private const string IsServerError = "status BETWEEN 500 AND 599";

    /// <summary>不受狀態條件影響的三欄筆數，一律排在 <see cref="MatchColumns"/> 之前。</summary>
    private const string BaselineColumns =
        $"count(*) AS baseline, count(status) AS with_status, count(*) FILTER (WHERE {IsServerError}) AS server_errors";

    /// <summary>
    /// 把比例轉成可排序的整數，等同以原分數比較。兩個不同分數至少相差 1 / (兩分母相乘)，
    /// 放大 10^24 倍後必有不同的整數部分，因此在每組 10^12 筆以內都精確。未知比例為 NULL。
    /// </summary>
    internal const string ExactRatio =
        "(server_errors::HUGEINT * 1000000000000000000000000::HUGEINT) // nullif(with_status, 0)::HUGEINT";

    private readonly string _where;
    private readonly string _isMatch;
    private readonly List<(string Name, object Value)> _filterParameters = [];
    private readonly List<(string Name, object Value)> _statusParameters = [];

    /// <param name="background">圖表背景。</param>
    /// <param name="period">已套用的時段。</param>
    /// <param name="status">狀態條件。</param>
    /// <param name="sourceIds">已排除未知 ID 的來源。<see langword="null"/> 代表全部。</param>
    public AnalysisSql(AnalysisBackground background, UtcTickRange? period, StatusFilter status, IReadOnlyList<int>? sourceIds)
    {
        var conditions = new List<string>();
        if (sourceIds is not null)
        {
            conditions.Add($"source_id IN ({string.Join(", ", sourceIds.Select((_, i) => $"$s{i}"))})");
            _filterParameters.AddRange(sourceIds.Select((id, i) => ($"s{i}", (object)id)));
        }

        switch (background.Uri)
        {
            case UriFilter.AnyUri:
                break;
            case UriFilter.MissingUri:
                conditions.Add("uri_stem IS NULL");
                break;
            case UriFilter.ExactUri exact:
                conditions.Add("uri_stem = $uri");
                _filterParameters.Add(("uri", exact.Value));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(background));
        }

        if (period is not null)
        {
            conditions.Add("time_utc_ticks >= $start AND time_utc_ticks < $end");
            _filterParameters.AddRange([("start", period.Start), ("end", period.End)]);
        }

        switch (status)
        {
            case StatusFilter.AnyStatus:
                _isMatch = "TRUE";
                break;
            case StatusFilter.MissingStatus:
                _isMatch = "status IS NULL";
                break;
            case StatusFilter.StatusRange range:
                _isMatch = "status BETWEEN $status_first AND $status_last";
                _statusParameters.AddRange([("status_first", range.First), ("status_last", range.Last)]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        _where = conditions.Count == 0 ? "" : $"WHERE {string.Join(" AND ", conditions)}";
    }

    /// <summary>只含基準條件的參數。</summary>
    public IReadOnlyList<(string Name, object Value)> FilterParameters => _filterParameters;

    /// <summary>基準與狀態條件的參數。</summary>
    public IReadOnlyList<(string Name, object Value)> Parameters => [.. _filterParameters, .. _statusParameters];

    /// <summary>
    /// 常數以 DECIMAL 表示，quantile_disc 取升冪第 ceil(95 × n / 100) 筆，不插值，與 <see cref="P95Latency.Rank"/> 相同。
    /// 加總 BIGINT 得到 HUGEINT，不會溢位。
    /// </summary>
    private string MatchColumns => $"""
        count(*) FILTER (WHERE {_isMatch}) AS matches,
        quantile_disc(time_taken_ms, 0.95) FILTER (WHERE {_isMatch}) AS p95,
        count(time_taken_ms) FILTER (WHERE {_isMatch}) AS p95_samples,
        sum(bytes_sent) FILTER (WHERE {_isMatch}) AS sent,
        count(bytes_sent) FILTER (WHERE {_isMatch}) AS sent_samples,
        sum(bytes_received) FILTER (WHERE {_isMatch}) AS received,
        count(bytes_received) FILTER (WHERE {_isMatch}) AS received_samples
        """;

    public string Summary => $"SELECT {BaselineColumns}, {MatchColumns} FROM requests {_where}";

    /// <summary>有效時間的首尾，以及缺時筆數。</summary>
    public string TimeSpan => $"""
        SELECT min(time_utc_ticks), max(time_utc_ticks), count(*) - count(time_utc_ticks)
        FROM requests {_where}
        """;

    /// <summary>只傳回有請求的桶，由呼叫端補上空桶。參數為 $width 與 $first。</summary>
    public string Buckets => $"""
        SELECT {BaselineColumns}, {MatchColumns}, time_utc_ticks // $width - $first AS bucket
        FROM requests
        {(_where.Length == 0 ? "WHERE" : $"{_where} AND")} time_utc_ticks IS NOT NULL
        GROUP BY bucket
        ORDER BY bucket
        """;

    /// <summary>
    /// 第一欄為總組數，頁碼超出範圍時仍傳回一列，其餘欄位為 NULL。
    /// 來源分組的參數 $group_sources 與 $group_keys 為等長清單，把來源對應到群組順序。
    /// </summary>
    public string GroupPage(GroupDimension dimension, GroupSort sort)
    {
        var (key, join) = dimension switch
        {
            GroupDimension.Uri => ("uri_stem", ""),
            GroupDimension.Host or GroupDimension.Site => ("group_order",
                "JOIN (SELECT unnest($group_sources) AS source_id, unnest($group_keys) AS group_order) AS members USING (source_id)"),
            _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
        };
        var order = sort switch
        {
            GroupSort.ServerErrors => "server_errors",
            GroupSort.ErrorRate => ExactRatio,
            GroupSort.Matches => "matches",
            _ => throw new ArgumentOutOfRangeException(nameof(sort)),
        } + " DESC NULLS LAST, baseline DESC, group_key ASC NULLS LAST";
        return $"""
            WITH grouped AS MATERIALIZED (
                SELECT {BaselineColumns}, count(*) FILTER (WHERE {_isMatch}) AS matches, {key} AS group_key
                FROM requests {join}
                {_where}
                GROUP BY {key}
            ), page AS (
                SELECT * FROM grouped ORDER BY {order} LIMIT $limit OFFSET $offset
            )
            SELECT total, baseline, with_status, server_errors, matches, group_key
            FROM (SELECT count(*) AS total FROM grouped) LEFT JOIN page ON TRUE
            ORDER BY {order}
            """;
    }

    public string MatchCount => $"SELECT count(*) FROM requests {MatchWhere}";

    /// <summary>欄位與排序和 <see cref="Sql.SelectRequestPage"/> 相同。</summary>
    public string MatchPage => Sql.RequestPage(MatchWhere);

    private string MatchWhere => $"{(_where.Length == 0 ? "WHERE" : $"{_where} AND")} {_isMatch}";
}
