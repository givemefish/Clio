using System.Globalization;
using Clio.Application;

namespace Clio.Storage.Tests;

/// <summary>005B B1：分批讀取不重複、不漏列，順序與 003 的分頁相同。</summary>
public sealed class ExportReaderTests : StoreFixture
{
    private static readonly DateTimeOffset Start = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

    private static ExportRequest Create(ExportScope scope)
    {
        Assert.True(ExportRequest.TryCreate(scope, [ExportField.SourceId, ExportField.LineNumber], ExportFormat.Csv, out var request, out _));
        return request;
    }

    private static (long, long) Key(ExportRow row) => (row.Values[0].Integer!.Value, row.Values[1].Integer!.Value);

    private async Task<List<(long, long)>> ReadAsync(ExportScope scope, int batchSize)
    {
        var keys = new List<(long, long)>();
        await foreach (var batch in new ExportReader(Store.Find(scope.Session)!, Create(scope)).ReadAsync(batchSize, default))
        {
            Assert.InRange(batch.Count, 1, batchSize);
            keys.AddRange(batch.Select(Key));
        }

        return keys;
    }

    /// <summary>三個來源共 60 筆，匯入順序與 ID 相反。大量同時刻，每 7 筆有 1 筆缺時。</summary>
    private Task<SessionSummary> ImportTiesAsync() => ImportAsync(
    [
        .. Enumerable.Range(1, 3).Select(id =>
        {
            var file = SampleData.File(id, $"{id}.log", SourceAttribution.Unknown,
                [.. Enumerable.Range(1, 20).Select(n => SampleData.Request(
                    id, n, n % 7 == 0 ? null : Start.AddTicks(n / 4), "GET", "/", n % 5 == 0 ? 500 : 200, null))],
                [.. Enumerable.Range(21, 5).Select(n => SampleData.Issue(id, n, IssueKind.LineTooLong))]);
            return file with { Source = file.Source with { Order = 3 - id } };
        }),
    ]);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(60)]
    [InlineData(1000)]
    public async Task B1_batches_cover_every_row_once_in_order(int batchSize)
    {
        var session = await ImportTiesAsync();
        // 由測試自行排序，不經過資料庫。
        var all = (from id in Enumerable.Range(1, 3)
                   from n in Enumerable.Range(1, 20)
                   orderby n % 7 == 0, n % 7 == 0 ? 0 : n / 4, 3 - id, n
                   select (Id: (long)id, Line: (long)n)).ToList();
        AnalysisCriteria Criteria(UtcTickRange? period, StatusFilter status, SourceScope sources) =>
            new(new(new(session.Id, sources, UriFilter.Any), period), status);

        Assert.Equal(all, await ReadAsync(ExportScope.Requests(session.Id, SourceScope.All), batchSize));
        Assert.Equal(
            all.Where(k => k.Id != 2 && k.Line % 5 == 0),
            await ReadAsync(ExportScope.Requests(Criteria(null, StatusFilter.Class(5), SourceScope.Of([1, 3, 99]))), batchSize));
        Assert.Equal(
            all.Where(k => k.Line % 7 != 0 && k.Line / 4 is 1 or 2),
            await ReadAsync(ExportScope.Requests(Criteria(new(Start.Ticks + 1, Start.Ticks + 3), StatusFilter.Any, SourceScope.All)), batchSize));
        Assert.Equal(
            from id in new long[] { 3, 2, 1 } from n in Enumerable.Range(21, 5) select (id, (long)n),
            await ReadAsync(ExportScope.Issues(session.Id, SourceScope.All), batchSize));
        Assert.Empty(await ReadAsync(ExportScope.Requests(session.Id, SourceScope.None), batchSize));
        Assert.Empty(await ReadAsync(ExportScope.Issues(session.Id, SourceScope.Of([99])), batchSize));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task B1_cancellation_and_release_stop_between_batches(bool isReleased)
    {
        var session = await ImportTiesAsync();
        using var cancellation = new CancellationTokenSource();
        var request = Create(ExportScope.Requests(session.Id, SourceScope.All));
        await using var batches = new ExportReader(Store.Find(session.Id)!, request).ReadAsync(10, cancellation.Token).GetAsyncEnumerator();
        Assert.True(await batches.MoveNextAsync());

        // 讀取在兩批之間沒有執行中的查詢，釋放不會等待它。
        await (isReleased ? Store.ReleaseAsync(session.Id) : cancellation.CancelAsync());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await batches.MoveNextAsync());
        if (isReleased)
        {
            Assert.Throws<InvalidOperationException>(() => Store.ReadAsync(request, default));
        }
    }
}
