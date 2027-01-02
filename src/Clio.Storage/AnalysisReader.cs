using System.Numerics;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>在一個已完成的工作階段上執行統計。聚合、百分位、排名與分頁都由 DuckDB 完成，只取回有限的結果。</summary>
internal sealed class AnalysisReader(StorageSession session)
{
    public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken) =>
        RunAsync(criteria, new AnalysisSummary(new(0, default), MatchMetrics.None), (connection, sql, token) =>
            connection.Query(
                sql.Summary, sql.Parameters, r => new AnalysisSummary(ReadBaseline(r, 0), ReadMatches(r, 3)), token).Single(),
            cancellationToken);

    public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken) =>
        RunAsync(new(new(query.Background, null), query.Status), new Trend(null, [], 0), (connection, sql, token) =>
        {
            var (earliest, latest, missing) = connection.Query(
                sql.TimeSpan, sql.FilterParameters, r => (r.GetNullableInt64(0), r.GetNullableInt64(1), r.GetInt64(2)), token).Single();
            if (BucketLayout.Create(earliest, latest) is not { } layout)
            {
                return new(null, [], missing);
            }

            var filled = connection.Query(
                sql.Buckets, [.. sql.Parameters, ("width", layout.Width), ("first", layout.FirstIndex)],
                r => (Index: r.GetInt64(10), Background: ReadBaseline(r, 0), Matches: ReadMatches(r, 3)), token)
                .ToDictionary(r => r.Index);
            return new(
                layout,
                [
                    .. Enumerable.Range(0, layout.Count).Select(i => filled.TryGetValue(i, out var bucket)
                        ? new TrendBucket(layout[i], bucket.Background, bucket.Matches)
                        : new TrendBucket(layout[i], new(0, default), MatchMetrics.None)),
                ],
                missing);
        }, cancellationToken);

    public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken) =>
        RunAsync(query.Criteria, new Page<GroupRow>([], query.PageNumber, 0), (connection, sql, token) =>
        {
            var text = sql.GroupPage(query.Dimension, query.Sort);
            List<(string, object)> parameters =
                [.. sql.Parameters, ("limit", (long)query.PageSize), ("offset", (query.PageNumber - 1L) * query.PageSize)];
            Func<DuckDBDataReader, GroupKey> key = r => new GroupKey.Uri(r.GetNullableString(5));
            if (query.Dimension != GroupDimension.Uri)
            {
                var groups = SourceGroup.Create(session.Summary!.Sources, query.Dimension, token).ToDictionary(g => g.Order);
                var members = groups.Values.SelectMany(g => g.SourceIds.Select(id => (Id: id, g.Order))).ToList();
                parameters.Add(("group_sources", members.Select(m => m.Id).ToList()));
                parameters.Add(("group_keys", members.Select(m => m.Order).ToList()));
                key = r => groups[r.GetInt32(5)].Key;
            }

            var rows = connection.Query(
                text, parameters,
                r => (Total: r.GetInt64(0), Row: r.IsDBNull(1) ? null : new GroupRow(key(r), ReadBaseline(r, 1), r.GetInt64(4))), token);
            return new([.. rows.Select(r => r.Row).OfType<GroupRow>()], query.PageNumber, rows[0].Total);
        }, cancellationToken);

    public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken) =>
        GetPageAsync(query, sql => sql.MatchPage, r => r.ReadRequestSummary(session.Id), cancellationToken);

    /// <summary>範圍與排序和 <see cref="GetMatchesAsync"/> 相同。原始欄位一律為空。</summary>
    public Task<Page<RequestDetail>> GetExportPageAsync(MatchQuery query, CancellationToken cancellationToken) =>
        GetPageAsync(query, sql => sql.ExportPage, r => r.ReadExportDetail(session.Id), cancellationToken);

    private Task<Page<T>> GetPageAsync<T>(
        MatchQuery query, Func<AnalysisSql, string> page, Func<DuckDBDataReader, T> map, CancellationToken cancellationToken) =>
        RunAsync(query.Criteria, new Page<T>([], query.PageNumber, 0), (connection, sql, token) =>
        {
            var offset = (query.PageNumber - 1L) * query.PageSize;
            var total = connection.Query(sql.MatchCount, sql.Parameters, r => r.GetInt64(0), token).Single();
            List<T> items = offset >= total ? [] : connection.Query(
                page(sql), [.. sql.Parameters, ("limit", (long)query.PageSize), ("offset", offset)], map, token);
            return new(items, query.PageNumber, total);
        }, cancellationToken);

    /// <summary>
    /// 掃描來源、組成條件與查詢都在背景進行，呼叫端只等待結果。
    /// 未知的來源 ID 在此排除，沒有任何來源時不查詢，直接傳回 <paramref name="empty"/>。
    /// </summary>
    private Task<T> RunAsync<T>(
        AnalysisCriteria criteria, T empty, Func<DuckDBConnection, AnalysisSql, CancellationToken, T> query, CancellationToken cancellationToken) =>
        session.RunAsync((connection, token) =>
        {
            var sql = CreateSql(session, criteria, token);
            return sql is null ? empty : query(connection, sql, token);
        }, cancellationToken);

    /// <summary>未知的來源 ID 在此排除，沒有任何來源時傳回 <see langword="null"/>。</summary>
    internal static AnalysisSql? CreateSql(StorageSession session, AnalysisCriteria criteria, CancellationToken cancellationToken)
    {
        var (background, period) = criteria.Baseline;
        var sources = session.Summary!.Sources;
        var ids = new List<int>();
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (background.Sources.Contains(source.SourceId))
            {
                ids.Add(source.SourceId);
            }
        }

        return ids.Count == 0 ? null : new(background, period, criteria.Status, ids.Count == sources.Count ? null : ids);
    }

    private static BaselineCounts ReadBaseline(DuckDBDataReader reader, int start) =>
        new(reader.GetInt64(start), new(reader.GetInt64(start + 2), reader.GetInt64(start + 1)));

    private static MatchMetrics ReadMatches(DuckDBDataReader reader, int start) => new(
        reader.GetInt64(start),
        new(reader.GetNullableInt64(start + 1), reader.GetInt64(start + 2)),
        new(ReadTotal(reader, start + 3), reader.GetInt64(start + 4)),
        new(ReadTotal(reader, start + 5), reader.GetInt64(start + 6)));

    private static Int128? ReadTotal(DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : (Int128)reader.GetFieldValue<BigInteger>(ordinal);
}
