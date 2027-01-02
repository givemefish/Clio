using System.Runtime.CompilerServices;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>以固定排序的位置接續，分批讀取匯出資料。工作階段完成後不再改變，因此各批之間不會重複或漏列。</summary>
internal sealed class ExportReader(StorageSession session, ExportRequest request)
{
    public const int BatchSize = 10_000;

    private readonly ExportProjection _projection = new(request, session.Summary!);

    /// <summary>一批的最後一列。</summary>
    private sealed record Position(long? Ticks, int Order, long Line);

    public async IAsyncEnumerable<IReadOnlyList<ExportRow>> ReadAsync(
        int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var requests = request.Scope as ExportScope.RequestScope;
        var criteria = requests?.Criteria
            ?? new(new(new(request.Scope.Session, request.Scope.Sources, UriFilter.Any), null), StatusFilter.Any);
        if (AnalysisReader.CreateSql(session, criteria, cancellationToken) is not { } sql)
        {
            yield break;
        }

        // 解析問題只有一段。限定時段時不含缺時的請求，因此不需第二段。
        bool[] parts = requests is null || criteria.Baseline.Period is not null ? [true] : [true, false];
        foreach (var isTimed in parts)
        {
            Position? last = null;
            int count;
            do
            {
                var text = requests is null
                    ? Sql.ExportIssueBatch(sql.MatchWhere, last is not null)
                    : Sql.ExportRequestBatch(sql.MatchWhere, isTimed, last is not null);
                List<(string, object)> parameters = [.. sql.Parameters, ("limit", (long)batchSize)];
                if (last is not null)
                {
                    parameters.AddRange([("after_order", last.Order), ("after_line", last.Line)]);
                    if (last.Ticks is { } ticks)
                    {
                        parameters.Add(("after_ticks", ticks));
                    }
                }

                ExportRow[] rows;
                (rows, last) = await session.RunAsync(
                    (connection, token) =>
                    {
                        Position? position = null;
                        var batch = connection.Query(text, parameters, r =>
                        {
                            (var row, position) = requests is null ? ReadIssue(r) : ReadRequest(r);
                            return row;
                        }, token);
                        return (batch.ToArray(), position);
                    }, cancellationToken).ConfigureAwait(false);
                count = rows.Length;
                if (count > 0)
                {
                    yield return rows;
                }
            }
            while (count == batchSize);
        }
    }

    private (ExportRow, Position) ReadRequest(DuckDBDataReader reader)
    {
        var detail = reader.ReadExportDetail(session.Id);
        return (_projection.Project(detail), new(detail.Summary.TimeUtc?.UtcTicks, reader.GetInt32(21), detail.Summary.Key.LineNumber));
    }

    private (ExportRow, Position) ReadIssue(DuckDBDataReader reader)
    {
        var issue = DuckDbSessionStore.ReadIssue(reader, session.Id);
        return (_projection.Project(issue), new(null, reader.GetInt32(4), issue.Key.LineNumber));
    }
}
