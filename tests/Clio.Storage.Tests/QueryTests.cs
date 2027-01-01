using Clio.Application;

namespace Clio.Storage.Tests;

public sealed class QueryTests : StoreFixture
{
    [Fact]
    public async Task B1_fixed_samples_keep_counts_nulls_and_64_bit_values()
    {
        var session = await ImportAsync(SampleData.AB());

        Assert.Equal([(3, 1), (1, 2)], session.Sources.Select(s => (s.RequestCount, s.IssueCount)));
        await AssertCountsAsync(session, SourceScope.All, 4, 3);
        await AssertCountsAsync(session, SourceScope.Of([1]), 3, 1);
        await AssertCountsAsync(session, SourceScope.Of([2]), 1, 2);

        var line3 = await Store.GetRequestDetailAsync(new(session.Id, 1, 3), default);
        Assert.Equal(new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), line3!.Summary.TimeUtc);
        Assert.Equal(TimeSpan.Zero, line3.Summary.TimeUtc!.Value.Offset);
        Assert.Equal(4294967296, line3.BytesSent);
        Assert.Equal(0, line3.Summary.TimeTakenMilliseconds);

        var line5 = await Store.GetRequestDetailAsync(new(session.Id, 1, 5), default);
        Assert.Equal(("/orders", 503), (line5!.Summary.UriStem, line5.Summary.Status));
        Assert.Null(line5.Summary.TimeUtc);
        Assert.Null(line5.Summary.TimeTakenMilliseconds);
        Assert.Null(line5.BytesSent);

        // 保留欄序與「-」，null 代表已遮罩。
        Assert.Equal(
            [new("sc-status", "503"), new("cs-uri-stem", "/orders"), new("time-taken", "-"), new RawField("x-trace", null)],
            line5.Fields);

        var issues = await IssuesAsync(session, SourceScope.All);
        Assert.Equal(
            [(1, 6L, IssueKind.FieldCountMismatch, null), (2, 1L, IssueKind.MissingFieldsDirective, null), (2, 3L, IssueKind.InvalidNumber, "time-taken")],
            issues.Items.Select(i => (i.Key.SourceId, i.Key.LineNumber, i.Kind, i.FieldName)));
    }

    [Fact]
    public async Task Every_column_round_trips_without_mixing()
    {
        var file = SampleData.File(1, "all.log", SourceAttribution.Unknown,
            [
                new(new(new(default, 1, long.MaxValue), new(2026, 2, 28, 23, 59, 59, 123, TimeSpan.Zero), "GET", "/%E8%A8%82%E5%96%AE'\";--訂單\0😀", 404, 5_000_000_001),
                    15, 4294967295, "2001:db8::1", 5_000_000_002, 5_000_000_003,
                    [new("x-名稱", ""), new("x-名稱2", "a\0b'😀"), new("cs(Cookie)", null)]),
                new(new(new(default, 1, 1), null, null, null, null, null), null, null, null, null, null, []),
            ], []);

        var session = await ImportAsync([file]);

        foreach (var expected in file.Requests)
        {
            var key = expected.Summary.Key with { Session = session.Id };
            var actual = await Store.GetRequestDetailAsync(key, default);
            Assert.Equal(expected.Summary with { Key = key }, actual!.Summary);
            Assert.Equal(expected.Fields, actual.Fields);
            Assert.Equal(
                (expected.SubStatus, expected.Win32Status, expected.ClientIp, expected.BytesSent, expected.BytesReceived),
                (actual.SubStatus, actual.Win32Status, actual.ClientIp, actual.BytesSent, actual.BytesReceived));
        }
    }

    [Fact]
    public async Task B2_pages_can_be_read_repeatedly_without_gaps()
    {
        var session = await ImportAsync(SampleData.Paging(), batchSize: 150);

        foreach (var number in (int[])[1, 3, 2, 1, 3, 2])
        {
            var page = await RequestsAsync(session, SourceScope.All, number);
            var first = (number - 1) * 200 + 1;
            var count = number == 3 ? 1 : 200;
            Assert.Equal((number, 401L), (page.PageNumber, page.TotalCount));
            Assert.Equal(
                Enumerable.Range(first, count).Select(n => (new EntryKey(session.Id, 1, n + 1), (string?)$"/item/{n}")),
                page.Items.Select(r => (r.Key, r.UriStem)));
        }

        var past = await RequestsAsync(session, SourceScope.All, 4);
        Assert.Equal((401L, 0), (past.TotalCount, past.Items.Count));
        Assert.Empty((await RequestsAsync(session, SourceScope.All, int.MaxValue, int.MaxValue)).Items);
        await AssertCountsAsync(session, SourceScope.None, 0, 0);
        Assert.Equal((0L, 0), ((await IssuesAsync(session, SourceScope.All)).TotalCount, (await IssuesAsync(session, SourceScope.All)).Items.Count));
    }

    [Fact]
    public async Task B3_same_name_and_line_stay_separate()
    {
        SampleFile[] files =
        [
            SampleData.File(1, "it's.log", SourceAttribution.Unknown,
                [SampleData.Request(1, 5, null, "GET", "/first", 200, 1, new RawField("x", "'1'"))], []),
            SampleData.File(2, "it's.log", SourceAttribution.Unknown,
                [SampleData.Request(2, 5, null, "POST", "/second", 500, 2, new RawField("x", "'2'"))], []),
        ];

        var session = await ImportAsync(files);

        Assert.Equal(["it's.log", "it's.log"], session.Sources.Select(s => s.DisplayName));
        var first = await Store.GetRequestDetailAsync(new(session.Id, 1, 5), default);
        var second = await Store.GetRequestDetailAsync(new(session.Id, 2, 5), default);
        Assert.Equal(("/first", "'1'"), (first!.Summary.UriStem, first.Fields[0].Value));
        Assert.Equal(("/second", "'2'"), (second!.Summary.UriStem, second.Fields[0].Value));
        Assert.Null(await Store.GetRequestDetailAsync(new(session.Id, 3, 5), default));
        Assert.Null(await Store.GetRequestDetailAsync(new(session.Id, 1, 6), default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task B5_list_reads_only_summary_columns_and_one_page(int sourceCount)
    {
        var session = await ImportAsync(SampleData.M());
        (string, object)[] parameters =
            [("limit", 200L), ("offset", 0L), .. Enumerable.Range(0, sourceCount).Select(i => ($"s{i}", (object)(i + 1)))];

        var plan = string.Join('\n', Raw(session.Id, "EXPLAIN " + Sql.SelectRequestPage(sourceCount), parameters));

        Assert.Contains("Top N", plan);
        Assert.Contains("uri_stem", plan);
        Assert.DoesNotContain("field_names", plan);
        Assert.DoesNotContain("field_values", plan);
        Assert.DoesNotContain("client_ip", plan);
    }

    [Fact]
    public async Task B6_scopes_never_widen()
    {
        var session = await ImportAsync(SampleData.M());

        await AssertCountsAsync(session, SourceScope.All, 18, 4);
        await AssertCountsAsync(session, SourceScope.Of([1, 2, 3, 5]), 12, 2);
        await AssertCountsAsync(session, SourceScope.Of([5, 3, 1, 2, 5, 1]), 12, 2);
        await AssertCountsAsync(session, SourceScope.Of([7]), 1, 1);
        await AssertCountsAsync(session, SourceScope.None, 0, 0);
        await AssertCountsAsync(session, SourceScope.Of([99, -1]), 0, 0);
        await AssertCountsAsync(session, SourceScope.Of([7, 99]), 1, 1);
        await AssertCountsAsync(session, SourceScope.Of([1, 2, 3, 4, 5, 6, 7]), 18, 4);
        Assert.Equal(SampleData.M().Select(f => f.Source.Attribution), session.Sources.Select(s => s.Attribution));
    }

    [Fact]
    public async Task B6_final_attribution_replaces_the_confirmed_one()
    {
        var files = SampleData.M();
        await using var writer = await Store.BeginAsync([.. files.Select(f => f.Source)], default);
        var conflict = new SourceAttribution("Production", null, "W3SVC1", HostEvidence.None, HasConflict: true);

        var session = await writer.CompleteAsync(new Dictionary<int, SourceAttribution> { [4] = conflict }, default);

        Assert.Equal(conflict, session.Sources[3].Attribution);
        Assert.Equal(files[4].Source.Attribution, session.Sources[4].Attribution);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], session.Sources.Select(s => s.SourceId));
    }

    [Fact]
    public async Task B7_same_time_follows_source_order_and_missing_time_is_last()
    {
        // 反向寫入，確認順序來自查詢。ID 與順序相反，確認不是依 ID 排序。
        var files = SampleData.M();
        files = [.. files.Select(f => f with { Source = f.Source with { Order = 7 - f.Source.Id } }).Reverse()];
        var reversed = await ImportAsync(files);
        var natural = await ImportAsync([.. SampleData.M().Reverse()]);

        var requests = (await RequestsAsync(natural, SourceScope.All)).Items.Select(r => (r.Key.SourceId, r.Key.LineNumber)).ToList();
        Assert.Equal((5, 7L), requests[requests.IndexOf((1, 6L)) + 1]);
        Assert.Equal((7, 3L), requests[^1]);
        Assert.Equal([(1, 8L), (4, 7L), (5, 6L), (7, 1L)],
            (await IssuesAsync(natural, SourceScope.All)).Items.Select(i => (i.Key.SourceId, i.Key.LineNumber)));

        requests = [.. (await RequestsAsync(reversed, SourceScope.All)).Items.Select(r => (r.Key.SourceId, r.Key.LineNumber))];
        Assert.Equal((1, 6L), requests[requests.IndexOf((5, 7L)) + 1]);
        Assert.Equal((7, 3L), requests[^1]);
        Assert.Equal([(7, 1L), (5, 6L), (4, 7L), (1, 8L)],
            (await IssuesAsync(reversed, SourceScope.All)).Items.Select(i => (i.Key.SourceId, i.Key.LineNumber)));
    }

    [Fact]
    public async Task B7_paging_across_files_matches_one_global_sort()
    {
        // 401 筆輪流分到兩檔，第 200、201 筆同時。第 201 筆排在順序較後的來源。
        var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(1, 401)
            .Select(n => SampleData.Request(n % 2 == 0 ? 1 : 2, n + 1, start.AddSeconds(n == 201 ? 200 : n), "GET", $"/item/{n}", 200, n))
            .ToList();
        var random = new Random(1);
        SampleFile[] files = [.. ((int[])[2, 1]).Select(id => SampleData.File(id, "same.log", SourceAttribution.Unknown,
            [.. rows.Where(r => r.Summary.Key.SourceId == id).OrderBy(_ => random.Next())], []))];

        var session = await ImportAsync(files, batchSize: 7);

        var keys = new List<(int, long)>();
        for (var page = 1; page <= 3; page++)
        {
            keys.AddRange((await RequestsAsync(session, SourceScope.All, page)).Items.Select(r => (r.Key.SourceId, r.Key.LineNumber)));
        }

        Assert.Equal(Enumerable.Range(1, 401).Select(n => (n % 2 == 0 ? 1 : 2, n + 1L)), keys);
    }

    [Fact]
    public async Task R1_times_one_tick_apart_keep_their_order_and_value()
    {
        var time = new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset?[][] times =
        [
            [time.AddTicks(2), time.AddTicks(3), null, DateTimeOffset.MaxValue],
            [time.AddTicks(1), time.AddTicks(3), null, DateTimeOffset.MinValue],
        ];
        var session = await ImportAsync([.. times.Select((values, index) => SampleData.File(index + 1, "same.log", SourceAttribution.Unknown,
            [.. values.Select((value, line) => SampleData.Request(index + 1, line + 1, value, "GET", "/", 200, 1))], []))]);

        // 跨頁讀取，同一 tick 依來源順序，缺時排在最大時間之後。
        var rows = new List<RequestSummary>();
        for (var page = 1; page <= 3; page++)
        {
            rows.AddRange((await RequestsAsync(session, SourceScope.All, page, size: 3)).Items);
        }

        Assert.Equal([(2, 4L), (2, 1L), (1, 1L), (1, 2L), (2, 2L), (1, 4L), (1, 3L), (2, 3L)],
            rows.Select(r => (r.Key.SourceId, r.Key.LineNumber)));
        foreach (var row in rows)
        {
            var expected = times[row.Key.SourceId - 1][row.Key.LineNumber - 1];
            Assert.Equal(expected, row.TimeUtc);
            Assert.Equal(expected, (await Store.GetRequestDetailAsync(row.Key, default))!.Summary.TimeUtc);
        }
    }

    [Fact]
    public async Task B8_identical_attribution_is_told_apart_and_scope_changes_never_write()
    {
        var web01 = new SourceAttribution("Production", "WEB01", "W3SVC1", HostEvidence.ComputerName);
        var session = await ImportAsync(
        [
            SampleData.File(1, "u_ex260801.log", web01, [SampleData.Request(1, 5, null, "GET", "/one", 200, 1)], []),
            SampleData.File(2, "u_ex260801.log", web01, [SampleData.Request(2, 5, null, "GET", "/two", 200, 2)], []),
        ]);
        var database = Path.Combine(Store.Find(session.Id)!.Directory, "session.duckdb");
        long[] Sizes() => [.. ((string[])[database, database + ".wal"]).Select(f => File.Exists(f) ? new FileInfo(f).Length : -1)];
        var before = Sizes();

        for (var id = 1; id <= 2; id++)
        {
            var only = Assert.Single((await RequestsAsync(session, SourceScope.Of([id]))).Items);
            Assert.Equal(id == 1 ? "/one" : "/two", only.UriStem);
            Assert.Equal(only, (await Store.GetRequestDetailAsync(only.Key, default))!.Summary);
        }

        Assert.Equal(before, Sizes());
    }

    [Fact]
    public async Task Invalid_page_is_rejected()
    {
        var session = await ImportAsync(SampleData.AB());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RequestsAsync(session, SourceScope.All, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RequestsAsync(session, SourceScope.All, 1, 0));
    }

    [Fact]
    public async Task Native_library_is_the_recorded_version()
    {
        var session = await ImportAsync(SampleData.AB());

        Assert.Equal(["v2.0.1"], Raw(session.Id, "SELECT version()"));
        if (OperatingSystem.IsWindows())
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var modules = process.Modules.Cast<System.Diagnostics.ProcessModule>()
                .Select(m => m.FileName).Where(f => f.Contains("duckdb", StringComparison.OrdinalIgnoreCase)
                    && !f.Contains("DuckDB.NET", StringComparison.OrdinalIgnoreCase));
            Assert.Equal([Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "duckdb.dll")], modules, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(System.Runtime.InteropServices.Architecture.X64, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
        }
    }

    [Fact]
    public async Task Paths_are_not_stored_and_extensions_stay_off()
    {
        var session = await ImportAsync(SampleData.AB());

        foreach (var table in (string[])["sources", "requests", "issues"])
        {
            Assert.DoesNotContain(Raw(session.Id, $"SELECT * FROM {table}"), row => row.Contains(SampleData.Secret));
        }

        Assert.Equal(
            ["autoinstall_known_extensions|false", "autoload_known_extensions|false", "enable_external_access|false"],
            Raw(session.Id, """
                SELECT name, value FROM duckdb_settings()
                WHERE name IN ('autoinstall_known_extensions', 'autoload_known_extensions', 'enable_external_access')
                ORDER BY name
                """));
    }
}
