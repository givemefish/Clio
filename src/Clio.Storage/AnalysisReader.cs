using System.Numerics;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>在一個已完成的工作階段上執行統計。聚合、百分位、排名與分頁都由 DuckDB 完成，只取回有限的結果。</summary>
internal sealed class AnalysisReader(StorageSession session)
{
    private IReadOnlyList<SourceSummary> Sources => session.Summary!.Sources;

    public async Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken)
    {
        if (!TryCreate(criteria, out var sql))
        {
            return new(new(0, default), MatchMetrics.None);
        }

        var rows = await session.RunAsync(
            (connection, token) => connection.Query(
                sql.Summary, sql.Parameters, r => new AnalysisSummary(ReadBaseline(r, 0), ReadMatches(r, 3)), token),
            cancellationToken).ConfigureAwait(false);
        return rows.Single();
    }

    public async Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken)
    {
        if (!TryCreate(new(new(query.Background, null), query.Status), out var sql))
        {
            return new(null, [], 0);
        }

        return await session.RunAsync((connection, token) =>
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
            return new Trend(
                layout,
                [
                    .. Enumerable.Range(0, layout.Count).Select(i => filled.TryGetValue(i, out var bucket)
                        ? new TrendBucket(layout[i], bucket.Background, bucket.Matches)
                        : new TrendBucket(layout[i], new(0, default), MatchMetrics.None)),
                ],
                missing);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken)
    {
        if (!TryCreate(query.Criteria, out var sql))
        {
            return new([], query.PageNumber, 0);
        }

        List<(string, object)> parameters =
            [.. sql.Parameters, ("limit", (long)query.PageSize), ("offset", (query.PageNumber - 1L) * query.PageSize)];
        Func<DuckDBDataReader, GroupKey> key = r => new GroupKey.Uri(r.GetNullableString(5));
        if (query.Dimension != GroupDimension.Uri)
        {
            var groups = SourceGroup.Create(Sources, query.Dimension).ToDictionary(g => g.Order);
            var members = groups.Values.SelectMany(g => g.SourceIds.Select(id => (Id: id, g.Order))).ToList();
            parameters.Add(("group_sources", members.Select(m => m.Id).ToList()));
            parameters.Add(("group_keys", members.Select(m => m.Order).ToList()));
            key = r => groups[r.GetInt32(5)].Key;
        }

        var text = sql.GroupPage(query.Dimension, query.Sort);
        var rows = await session.RunAsync(
            (connection, token) => connection.Query(
                text, parameters,
                r => (Total: r.GetInt64(0), Row: r.IsDBNull(1) ? null : new GroupRow(key(r), ReadBaseline(r, 1), r.GetInt64(4))), token),
            cancellationToken).ConfigureAwait(false);
        return new([.. rows.Select(r => r.Row).OfType<GroupRow>()], query.PageNumber, rows[0].Total);
    }

    public async Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken)
    {
        if (!TryCreate(query.Criteria, out var sql))
        {
            return new([], query.PageNumber, 0);
        }

        var offset = (query.PageNumber - 1L) * query.PageSize;
        return await session.RunAsync((connection, token) =>
        {
            var total = connection.Query(sql.MatchCount, sql.Parameters, r => r.GetInt64(0), token).Single();
            List<RequestSummary> items = offset >= total ? [] : connection.Query(
                sql.MatchPage, [.. sql.Parameters, ("limit", (long)query.PageSize), ("offset", offset)],
                r => r.ReadRequestSummary(session.Id), token);
            return new Page<RequestSummary>(items, query.PageNumber, total);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>未知的來源 ID 在此排除。沒有任何來源時傳回 <see langword="false"/>，不需查詢。</summary>
    private bool TryCreate(AnalysisCriteria criteria, out AnalysisSql sql)
    {
        var (background, period) = criteria.Baseline;
        int[] ids = [.. Sources.Select(s => s.SourceId).Where(background.Sources.Contains)];
        sql = new(background, period, criteria.Status, ids.Length == Sources.Count ? null : ids);
        return ids.Length > 0;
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
