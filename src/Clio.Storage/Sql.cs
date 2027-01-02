namespace Clio.Storage;

/// <summary>全部 SQL。值一律以參數傳入，欄位清單固定。</summary>
internal static class Sql
{
    /// <summary>
    /// 資料庫檔案本身界定工作階段，因此不存工作階段 ID。source_order 重複存放，排序時不需連結 sources。
    /// time_utc_ticks 為 .NET 的 UTC ticks（100 奈秒），完整保留解析器接受的精度與年份。
    /// field_values 的 NULL 代表已遮罩。
    /// </summary>
    public const string CreateSchema = """
        CREATE TABLE sources (
            source_id INTEGER NOT NULL,
            source_order INTEGER NOT NULL,
            display_name VARCHAR NOT NULL,
            environment VARCHAR,
            host VARCHAR,
            site VARCHAR,
            host_evidence INTEGER NOT NULL,
            has_conflict BOOLEAN NOT NULL,
            has_site_conflict BOOLEAN NOT NULL,
            is_site_from_rule BOOLEAN NOT NULL,
            request_count BIGINT NOT NULL,
            issue_count BIGINT NOT NULL
        );
        CREATE TABLE requests (
            source_id INTEGER NOT NULL,
            source_order INTEGER NOT NULL,
            line_number BIGINT NOT NULL,
            time_utc_ticks BIGINT,
            method VARCHAR,
            uri_stem VARCHAR,
            status INTEGER,
            sub_status INTEGER,
            win32_status BIGINT,
            bytes_sent BIGINT,
            bytes_received BIGINT,
            time_taken_ms BIGINT,
            client_ip VARCHAR,
            field_names VARCHAR[] NOT NULL,
            field_values VARCHAR[] NOT NULL,
            peer_ip VARCHAR,
            source_ip VARCHAR,
            origin_evidence INTEGER NOT NULL,
            origin_unknown_reason INTEGER,
            device_state INTEGER NOT NULL,
            browser VARCHAR,
            operating_system VARCHAR,
            device_kind INTEGER,
            referer_state INTEGER NOT NULL,
            referer_site VARCHAR
        );
        CREATE TABLE issues (
            source_id INTEGER NOT NULL,
            source_order INTEGER NOT NULL,
            line_number BIGINT NOT NULL,
            kind INTEGER NOT NULL,
            field_name VARCHAR
        );
        """;

    public const string SkipCheckpoint = "PRAGMA disable_checkpoint_on_shutdown";

    public const string CountBySource = """
        SELECT source_id, sum(requests)::BIGINT, sum(issues)::BIGINT
        FROM (
            SELECT source_id, count(*) AS requests, 0 AS issues FROM requests GROUP BY source_id
            UNION ALL
            SELECT source_id, 0, count(*) FROM issues GROUP BY source_id
        )
        GROUP BY source_id
        """;

    /// <summary>同一行只能是一筆請求或一筆問題。</summary>
    public const string FindDuplicateKey = """
        SELECT 1
        FROM (
            SELECT source_id, line_number FROM requests
            UNION ALL
            SELECT source_id, line_number FROM issues
        )
        GROUP BY source_id, line_number
        HAVING count(*) > 1
        LIMIT 1
        """;

    public const string SelectSources = """
        SELECT source_id, display_name, environment, host, site, host_evidence, has_conflict, has_site_conflict, is_site_from_rule,
               request_count, issue_count
        FROM sources
        ORDER BY source_order
        """;

    public const string SelectRequest = """
        SELECT source_id, line_number, time_utc_ticks, method, uri_stem, status, time_taken_ms,
               sub_status, win32_status, client_ip, bytes_sent, bytes_received, field_names, field_values,
               peer_ip, source_ip, origin_evidence, origin_unknown_reason,
               device_state, browser, operating_system, device_kind, referer_state, referer_site
        FROM requests
        WHERE source_id = $source AND line_number = $line
        """;

    private const string RequestOrder = "ORDER BY time_utc_ticks ASC NULLS LAST, source_order ASC, line_number ASC";

    /// <param name="sourceCount">要過濾的來源數，參數為 $s0、$s1…。0 代表不過濾。</param>
    public static string SelectRequestPage(int sourceCount) => RequestPage(Filter(sourceCount));

    /// <param name="where">完整的 WHERE 子句，空字串代表不過濾。</param>
    public static string RequestPage(string where) => $"""
        SELECT source_id, line_number, time_utc_ticks, method, uri_stem, status, time_taken_ms
        FROM requests
        {where}
        {RequestOrder}
        LIMIT $limit OFFSET $offset
        """;

    /// <summary>匯出所需的結構化欄位。不含原始欄位與原始 c-ip，排序和 <see cref="RequestPage"/> 相同。</summary>
    /// <param name="where">完整的 WHERE 子句，空字串代表不過濾。</param>
    public static string ExportPage(string where) => $"""
        SELECT {ExportColumns}
        FROM requests
        {where}
        {RequestOrder}
        LIMIT $limit OFFSET $offset
        """;

    /// <summary>
    /// 從上一批的最後一列之後接續，不使用 OFFSET，因此每批只保留 $limit 列。最後一欄為 source_order。
    /// 缺時的請求排在最後，另以 <paramref name="isTimed"/> 為 <see langword="false"/> 的查詢讀取。
    /// </summary>
    /// <param name="where">完整的 WHERE 子句，不可為空。</param>
    /// <param name="isTimed">只取有時間或缺時的請求。</param>
    /// <param name="isContinued">參數含上一列的 $after_order、$after_line，有時間時另含 $after_ticks。</param>
    public static string ExportRequestBatch(string where, bool isTimed, bool isContinued) => $"""
        SELECT {ExportColumns}, source_order
        FROM requests
        {where} AND time_utc_ticks IS {(isTimed ? "NOT NULL" : "NULL")}
        {(!isContinued ? "" : isTimed ? $"AND time_utc_ticks >= $after_ticks AND (time_utc_ticks > $after_ticks OR {AfterPosition})" : $"AND {AfterPosition}")}
        {RequestOrder}
        LIMIT $limit
        """;

    /// <inheritdoc cref="ExportRequestBatch"/>
    public static string ExportIssueBatch(string where, bool isContinued) => $"""
        SELECT source_id, line_number, kind, field_name, source_order
        FROM issues
        {where} {(isContinued ? $"AND {AfterPosition}" : "")}
        ORDER BY source_order ASC, line_number ASC
        LIMIT $limit
        """;

    private const string AfterPosition = "(source_order > $after_order OR (source_order = $after_order AND line_number > $after_line))";

    private const string ExportColumns = """
        source_id, line_number, time_utc_ticks, method, uri_stem, status, time_taken_ms,
        sub_status, win32_status, bytes_sent, bytes_received,
        peer_ip, source_ip, origin_evidence, origin_unknown_reason,
        device_state, browser, operating_system, device_kind, referer_state, referer_site
        """;

    /// <inheritdoc cref="SelectRequestPage"/>
    public static string SelectIssuePage(int sourceCount) => $"""
        SELECT source_id, line_number, kind, field_name
        FROM issues
        {Filter(sourceCount)}
        ORDER BY source_order ASC, line_number ASC
        LIMIT $limit OFFSET $offset
        """;

    private static string Filter(int sourceCount) => sourceCount == 0
        ? ""
        : $"WHERE source_id IN ({string.Join(", ", Enumerable.Range(0, sourceCount).Select(i => $"$s{i}"))})";
}
