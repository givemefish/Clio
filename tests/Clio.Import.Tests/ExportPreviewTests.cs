using System.Collections;
using System.Globalization;
using Clio.Application;
using Clio.Application.Tests;

namespace Clio.Import.Tests;

/// <summary>005A A3、A4：以實際檔案、解析器、遮罩與 DuckDB 核對有界預覽。預期值取自樣本 T 的手寫內容。</summary>
public sealed class ExportPreviewTests : ImportFixture
{
    private static readonly ExportField[] Fields =
    [
        ExportField.SourceId, ExportField.LineNumber, ExportField.TimeUtc, ExportField.UriStem, ExportField.Status,
        ExportField.TimeTaken, ExportField.BytesSent, ExportField.BytesReceived,
    ];

    private async Task<SessionSummary> ImportTAsync()
    {
        var preparation = await PrepareAsync([.. SampleT.Write(Logs)]);
        var sources = preparation.Sources
            .Zip(SampleT.Files, (source, file) => source with { Id = file.Id, Attribution = file.Attribution, IsSiteManual = true })
            .ToList();
        return (await ImportAsync(new ImportRequest(sources, []))).Session;
    }

    private static ExportRequest Create(ExportScope scope, params ExportField[] fields)
    {
        Assert.True(ExportRequest.TryCreate(scope, fields, ExportFormat.Csv, out var request, out _));
        return request;
    }

    private static string Show(ExportRow row) => string.Join("|", row.Values.Select(v =>
        v.IsMissing ? "NULL" : v.Text ?? (v.Integer ?? v.UtcTicks)!.Value.ToString(CultureInfo.InvariantCulture)));

    private static string Expected(int source, long line)
    {
        var row = SampleT.Rows.Single(r => (r.Source, r.Line) == (source, line));
        object?[] values = [row.Source, row.Line, row.Ticks, row.Path, row.Status, row.Milliseconds, row.Sent, row.Received];
        return string.Join("|", values.Select(v => v is null ? "NULL" : Convert.ToString(v, CultureInfo.InvariantCulture)));
    }

    private async Task AssertAsync(ExportScope scope, params (int Source, long Line)[] keys)
    {
        var preview = await Store.GetPreviewAsync(Create(scope, Fields), 100, default);

        Assert.Equal(keys.Select(k => Expected(k.Source, k.Line)), preview.Rows.Select(Show));
        Assert.Equal(keys.Length, preview.MatchCount);
    }

    [Fact]
    public async Task A3_request_preview_follows_the_analysis_conditions()
    {
        var session = await ImportTAsync();
        const int a = SampleT.A, b = SampleT.B, c = SampleT.C;
        ExportScope Scope(UtcTickRange? period = null, StatusFilter? status = null, UriFilter? uri = null, SourceScope? sources = null) =>
            ExportScope.Requests(new AnalysisCriteria(
                new(new(session.Id, sources ?? SourceScope.All, uri ?? UriFilter.Any), period), status ?? StatusFilter.Any));
        UtcTickRange second = new(SampleT.At("10:01:00"), SampleT.At("10:02:00"));

        // 時間升冪，同時刻依來源順序，缺時排在最後。
        (int, long)[] all = [(a, 2), (a, 3), (b, 2), (b, 3), (a, 4), (b, 4), (a, 5), (c, 2)];
        await AssertAsync(Scope(), all);
        await AssertAsync(ExportScope.Requests(session.Id, SourceScope.All), all);

        // 起點含、終點不含，精度 100 奈秒。
        await AssertAsync(Scope(second), (a, 3), (b, 2), (b, 3), (a, 4));
        await AssertAsync(Scope(new(second.Start, second.End - 1)), (a, 3), (b, 2), (b, 3));
        await AssertAsync(Scope(new(second.Start + 1, second.End + 1)), (b, 3), (a, 4), (b, 4));

        await AssertAsync(Scope(second, StatusFilter.Class(5)), (a, 3), (b, 2));
        await AssertAsync(Scope(status: StatusFilter.Missing), (b, 3));
        await AssertAsync(Scope(uri: UriFilter.Exactly("/cart")), (b, 4), (a, 5));
        await AssertAsync(Scope(sources: SourceScope.Of([c, 99])), (c, 2));
        await AssertAsync(Scope(sources: SourceScope.None));
        await AssertAsync(Scope(new(0, 1)));
    }

    [Fact]
    public async Task A3_issue_preview_only_follows_the_sources()
    {
        var session = await ImportTAsync();
        var fields = ExportColumn.ForIssues.Select(f => f.Field).ToArray();

        foreach (var sources in new[] { SourceScope.All, SourceScope.Of([SampleT.A]) })
        {
            var preview = await Store.GetPreviewAsync(Create(ExportScope.Issues(session.Id, sources), fields), 10, default);
            Assert.Equal("1|正式|WEB01|商城|A.log|6|invalid_number|time-taken", Show(Assert.Single(preview.Rows)));
            Assert.Equal(1, preview.MatchCount);
        }

        foreach (var sources in new[] { SourceScope.None, SourceScope.Of([SampleT.B]) })
        {
            var preview = await Store.GetPreviewAsync(Create(ExportScope.Issues(session.Id, sources), fields), 10, default);
            Assert.Empty(preview.Rows);
            Assert.Equal(0, preview.MatchCount);
        }
    }

    [Fact]
    public async Task A3_preview_is_bounded_and_reports_the_full_count()
    {
        var session = await ImportAsync(Write("big.log", Log("sc-status", Enumerable.Repeat("200", 250))));
        var request = Create(ExportScope.Requests(session.Id, SourceScope.All), ExportField.LineNumber);

        foreach (var size in new[] { 1, ExportPreview.MaxRows })
        {
            var preview = await Store.GetPreviewAsync(request, size, default);
            Assert.Equal(250, preview.MatchCount);
            Assert.Equal(Enumerable.Range(2, size).Select(n => $"{n}"), preview.Rows.Select(Show));
            Assert.Throws<NotSupportedException>(() => ((IList)preview.Rows).Clear());
        }

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.GetPreviewAsync(request, 0, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.GetPreviewAsync(request, ExportPreview.MaxRows + 1, default));
    }

    [Fact]
    public async Task A2_preview_never_shows_masked_content_and_matches_the_detail()
    {
        const string secret = "SECRET-7f3a";
        var path = Write("s.log", Log(
            "date time cs-uri-stem cs-uri-query cs-username c-ip cs(User-Agent) cs(Cookie) cs(Referer) X-Forwarded-For x-custom sc-status sc-substatus sc-win32-status",
            $"2026-08-01 10:00:00 /pay {secret} {secret} 10.0.0.2 {secret} {secret} https://{secret}@example.test/{secret}?{secret} 192.0.2.10 {secret} 500 19 64",
            $"2026-08-01 10:00:01 /pay - - {secret} - - - - - 200 0 0"));
        var session = (await ImportAsync(Request(await PrepareAsync(path)) with { ProxySettings = SourceSamples.Proxies })).Session;
        var scope = ExportScope.Requests(session.Id, SourceScope.All);
        var preview = await Store.GetPreviewAsync(Create(scope, [.. scope.AvailableColumns.Select(c => c.Field)]), 10, default);

        Assert.Equal(2, preview.Rows.Count);
        Assert.All(preview.Rows, r => Assert.DoesNotContain(secret, Show(r), StringComparison.OrdinalIgnoreCase));
        Assert.Contains("|500|19|64|", Show(preview.Rows[0]));
        Assert.Contains("|10.0.0.2|192.0.2.10|forwarded_chain|NULL|", Show(preview.Rows[0]));
        Assert.EndsWith("|known|https://example.test", Show(preview.Rows[0]));
        Assert.Contains("|NULL|NULL|unknown|peer_invalid|missing|", Show(preview.Rows[1]));
    }

    [Fact]
    public async Task A4_cancellation_and_release_end_the_preview()
    {
        var session = await ImportTAsync();
        var requests = Create(ExportScope.Requests(session.Id, SourceScope.All), Fields);
        var issues = Create(ExportScope.Issues(session.Id, SourceScope.All), ExportField.IssueKind);

        foreach (var request in new[] { requests, issues })
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.GetPreviewAsync(request, 10, new(canceled: true)));
            // 取消後可用同一份要求重試。
            Assert.NotEmpty((await Store.GetPreviewAsync(request, 10, default)).Rows);
        }

        await Store.ReleaseAsync(session.Id);
        foreach (var request in new[] { requests, issues })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Store.GetPreviewAsync(request, 10, default));
        }
    }
}
