using Clio.Application;

namespace Clio.Storage.Tests;

/// <summary>003B B2 至 B4。樣本 T 的對帳在 Clio.Import.Tests。</summary>
public sealed class AnalysisTests : StoreFixture
{
    private static RequestDetail Row(
        int source, long line, string? uri = "/", int? status = 200, long? time = null, long? sent = null, long? received = null,
        long? ticks = null) =>
        new(new(new(default, source, line), ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null, null, uri, status, time),
            null, null, null, sent, received, []);

    private static SampleFile File(int id, IEnumerable<RequestDetail> rows, SourceAttribution? attribution = null) =>
        SampleData.File(id, $"{id}.log", attribution ?? SourceAttribution.Unknown, [.. rows], []);

    private static AnalysisCriteria Criteria(SessionSummary session, SourceScope? sources = null, UriFilter? uri = null, StatusFilter? status = null) =>
        new(new(new(session.Id, sources ?? SourceScope.All, uri ?? UriFilter.Any), null), status ?? StatusFilter.Any);

    private async Task<MatchMetrics> MatchesAsync(SessionSummary session, SourceScope? sources = null) =>
        (await Store.GetSummaryAsync(Criteria(session, sources), default)).Matches;

    private async Task<List<GroupRow>> GroupsAsync(AnalysisCriteria criteria, GroupDimension dimension, GroupSort sort, int size = 50)
    {
        var rows = new List<GroupRow>();
        for (var number = 1; ; number++)
        {
            var page = await Store.GetGroupsAsync(new(criteria, dimension, sort, number, size), default);
            Assert.Equal(number, page.PageNumber);
            if (page.Items.Count == 0)
            {
                // 超出範圍的頁碼仍回報總組數。
                Assert.Equal(rows.Count, page.TotalCount);
                return rows;
            }

            rows.AddRange(page.Items);
        }
    }

    [Fact]
    public async Task B2_p95_takes_the_documented_rank()
    {
        // 來源 n 有 1 至 n 毫秒，反向寫入。
        var session = await ImportAsync([.. Enumerable.Range(1, 130).Select(n => File(n, Enumerable.Range(1, n).Reverse().Select(ms => Row(n, ms, time: ms))))]);

        Assert.Equal(new P95Latency(19, 20), (await MatchesAsync(session, SourceScope.Of([20]))).Latency);
        Assert.Equal(new P95Latency(20, 21), (await MatchesAsync(session, SourceScope.Of([21]))).Latency);
        for (var n = 1; n <= 130; n++)
        {
            // ceil(95 × n / 100)，以整數另行計算。
            Assert.Equal(new P95Latency((95 * n + 99) / 100, n), (await MatchesAsync(session, SourceScope.Of([n]))).Latency);
        }
    }

    [Fact]
    public async Task B2_p95_handles_repeats_zero_and_missing_values()
    {
        var session = await ImportAsync(
        [
            File(1, [.. Enumerable.Range(1, 19).Select(n => Row(1, n, time: 7)), Row(1, 20, time: long.MaxValue)]),
            File(2, [Row(2, 1, time: 0), Row(2, 2)]),
            File(3, [Row(3, 1), Row(3, 2)]),
        ]);

        Assert.Equal(new P95Latency(7, 20), (await MatchesAsync(session, SourceScope.Of([1]))).Latency);
        Assert.Equal(new P95Latency(0, 1), (await MatchesAsync(session, SourceScope.Of([2]))).Latency);
        Assert.Equal(P95Latency.None, (await MatchesAsync(session, SourceScope.Of([3]))).Latency);
    }

    [Fact]
    public async Task B2_each_direction_keeps_its_own_samples_and_never_overflows()
    {
        var session = await ImportAsync(
        [
            File(1, [Row(1, 1, sent: long.MaxValue), Row(1, 2, sent: long.MaxValue), Row(1, 3, sent: 1)]),
            File(2, [Row(2, 1, received: long.MaxValue), Row(2, 2, received: long.MaxValue), Row(2, 3)]),
            File(3, [Row(3, 1, sent: 0, received: 0)]),
        ]);
        var twice = (Int128)long.MaxValue * 2;

        var first = await MatchesAsync(session, SourceScope.Of([1]));
        Assert.Equal((new ByteTotal(twice + 1, 3), ByteTotal.None), (first.Sent, first.Received));
        var second = await MatchesAsync(session, SourceScope.Of([2]));
        Assert.Equal((ByteTotal.None, new ByteTotal(twice, 2)), (second.Sent, second.Received));
        var all = await MatchesAsync(session);
        Assert.Equal((new ByteTotal(twice + 1, 4), new ByteTotal(twice, 3)), (all.Sent, all.Received));
        var zero = await MatchesAsync(session, SourceScope.Of([3]));
        Assert.Equal((new ByteTotal(0, 1), new ByteTotal(0, 1)), (zero.Sent, zero.Received));
    }

    [Fact]
    public async Task B2_ratio_is_unknown_without_any_status()
    {
        var session = await ImportAsync([File(1, [Row(1, 1, status: null), Row(1, 2, status: null)]), File(2, [Row(2, 1)])]);

        var unknown = (await Store.GetSummaryAsync(Criteria(session, SourceScope.Of([1])), default)).Baseline;
        Assert.Equal((2, 2, false), (unknown.Requests, unknown.MissingStatus, unknown.Errors.IsKnown));
        var known = (await Store.GetSummaryAsync(Criteria(session), default)).Baseline;
        Assert.Equal((3, 2, new ErrorRatio(0, 1)), (known.Requests, known.MissingStatus, known.Errors));
    }

    [Fact]
    public async Task B2_combined_values_come_from_all_rows()
    {
        // 兩組 P95 為 1 與 1000，比例為 0/99 與 1/1。平均會得到 500.5 與 50%。
        var start = SampleTime.Ticks;
        var session = await ImportAsync(
        [
            File(1, Enumerable.Range(1, 99).Select(n => Row(1, n, time: 1, ticks: start))),
            File(2, [Row(2, 1, status: 500, time: 1000, ticks: start + TimeSpan.TicksPerMinute)]),
        ]);

        var summary = await Store.GetSummaryAsync(Criteria(session), default);
        Assert.Equal((new P95Latency(1, 100), new ErrorRatio(1, 100)), (summary.Matches.Latency, summary.Baseline.Errors));
        var trend = await Store.GetTrendAsync(new(Criteria(session).Baseline.Background, StatusFilter.Any), default);
        Assert.Equal([1, 1000], trend.Buckets.Select(b => b.Matches.Latency.Milliseconds));
    }

    private static readonly DateTime SampleTime = new(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Trend_covers_the_first_and_last_legal_times()
    {
        var session = await ImportAsync([File(1, [Row(1, 1, ticks: 0), Row(1, 2, ticks: DateTime.MaxValue.Ticks), Row(1, 3)])]);

        var trend = await Store.GetTrendAsync(new(Criteria(session).Baseline.Background, StatusFilter.Any), default);

        Assert.Equal((223, 1), (trend.Buckets.Count, trend.MissingTime));
        Assert.Equal((1, 1, 2), (trend.Buckets[0].Matches.Requests, trend.Buckets[^1].Matches.Requests, trend.Buckets.Sum(b => b.Matches.Requests)));
        var last = Criteria(session) with { Baseline = new(Criteria(session).Baseline.Background, new(DateTime.MaxValue.Ticks, UtcTickRange.MaxEnd)) };
        Assert.Equal(2, Assert.Single((await Store.GetMatchesAsync(new(last, 1, 10), default)).Items).Key.LineNumber);
    }

    [Fact]
    public async Task B3_default_sort_pages_through_ties_without_gaps()
    {
        // 130 條 URL 的 5xx 數與基準筆數都相同，只能以 URL 排序。缺值置末。
        var tied = Enumerable.Range(1, 130).Select(n => $"/tie/{n}").ToList();
        var random = new Random(3);
        var rows = tied.Append(null).SelectMany(u => new[] { (u, 500), (u, 200) })
            .Concat([("/more", 500), ("/more", 200), ("/more", 200), ("/top", 500), ("/top", 503), ("/none", 200)])
            .OrderBy(_ => random.Next()).Select((r, i) => Row(1, i + 1, r.Item1, r.Item2)).ToList();
        var session = await ImportAsync([File(1, rows)]);

        var groups = await GroupsAsync(Criteria(session), GroupDimension.Uri, GroupSort.ServerErrors);

        Assert.Equal(["/top", "/more", .. tied.Order(StringComparer.Ordinal), null, "/none"], groups.Select(Uri));
        Assert.Equal(rows.Count, groups.Sum(g => g.Baseline.Requests));
    }

    [Fact]
    public async Task B3_ratio_and_match_sorts_use_the_same_tie_breakers()
    {
        (string Uri, int?[] Statuses)[] groups =
        [
            ("/unknown", [null, null, null]), ("/zero", [200]), ("/half-small", [500, 200]), ("/half-large", [500, 500, 200, 404]),
            ("/third", [500, 200, 200]), ("/all", [503]), ("/all-b", [502, null]),
        ];
        var session = await ImportAsync(
            [File(1, groups.SelectMany(g => g.Statuses.Select(s => (g.Uri, s))).Select((r, i) => Row(1, i + 1, r.Uri, r.s)))]);

        Assert.Equal(["/all-b", "/all", "/half-large", "/half-small", "/third", "/zero", "/unknown"],
            (await GroupsAsync(Criteria(session), GroupDimension.Uri, GroupSort.ErrorRate, size: 2)).Select(Uri));
        // 符合 200 的筆數，同為 0 或 1 時依基準筆數與 URL。
        Assert.Equal(["/third", "/half-large", "/half-small", "/zero", "/unknown", "/all-b", "/all"],
            (await GroupsAsync(Criteria(session, status: StatusFilter.Code(200)), GroupDimension.Uri, GroupSort.Matches, size: 2)).Select(Uri));
    }

    /// <summary>直接以聚合值執行正式的排序，不需產生大量請求。第一組都排在前面。</summary>
    [Theory]
    [InlineData(2_000_000_000_000, 2_000_000_000_001, 1_999_999_999_999, 2_000_000_000_000)]
    [InlineData(999_999_999_999, 1_000_000_000_000, 999_999_999_998, 999_999_999_999)]
    [InlineData(1, 3, 333_333_333_333, 1_000_000_000_000)]
    [InlineData(333_333_333_334, 999_999_999_999, 1, 3)]
    [InlineData(long.MaxValue - 1, long.MaxValue, long.MaxValue - 2, long.MaxValue - 1)]
    [InlineData(long.MaxValue, long.MaxValue, long.MaxValue - 1, long.MaxValue)]
    [InlineData(1, long.MaxValue - 1, 1, long.MaxValue)]
    [InlineData(1, long.MaxValue, 0, 1)]
    [InlineData(0, 1, 0, 0)]
    public async Task B3_ratio_sort_is_exact(long errors, long total, long otherErrors, long otherTotal)
    {
        var session = await ImportAsync(SampleData.AB());

        Assert.True(new ErrorRatio(errors, total).CompareTo(new(otherErrors, otherTotal)) > 0);
        // 較小的比例有較多基準筆數與較小的鍵，被誤判為同分時會排到前面。
        Assert.Equal(["first", "a"], RatioOrder(session, ("first", errors, total, 1), ("a", otherErrors, otherTotal, 2)));
    }

    [Fact]
    public async Task B3_equal_ratios_fall_through_to_the_baseline()
    {
        var session = await ImportAsync(SampleData.AB());

        Assert.Equal(["b", "a", "c"], RatioOrder(session,
            ("a", 1, 2, 5), ("b", long.MaxValue / 2, long.MaxValue - 1, 9), ("c", 500_000_000_000, 1_000_000_000_000, 5)));
        Assert.Equal(["b", "a"], RatioOrder(session, ("a", long.MaxValue, long.MaxValue, 1), ("b", 1, 1, 2)));
    }

    private List<string> RatioOrder(SessionSummary session, params (string Key, long Errors, long WithStatus, long Baseline)[] rows) =>
        Raw(session.Id, $"""
            SELECT group_key FROM (VALUES {string.Join(", ", rows.Select(r =>
                $"('{r.Key}', {r.Errors}::BIGINT, {r.WithStatus}::BIGINT, {r.Baseline}::BIGINT)"))})
                AS grouped(group_key, server_errors, with_status, baseline)
            ORDER BY {AnalysisSql.Order(GroupSort.ErrorRate)}
            """);

    [Fact]
    public async Task B3_source_groups_break_ties_by_import_order()
    {
        // ID 與匯入順序相反。名稱的字母順序也相反，確認不是依名稱排序。
        var attributions = new (string? Environment, string? Host)[] { ("P", "Z"), ("P", "Y"), (null, null), ("p", " z "), ("Q", "Z") };
        var files = attributions.Select((a, i) =>
        {
            var id = 50 - i;
            var file = File(id, [Row(id, 1, status: 500)], new(a.Environment, a.Host, "S", HostEvidence.Manual));
            return file with { Source = file.Source with { Order = i } };
        }).ToArray();
        var session = await ImportAsync(files);

        var groups = await GroupsAsync(Criteria(session), GroupDimension.Host, GroupSort.ServerErrors, size: 3);

        // Z 合併兩個來源，基準筆數為 2，其餘依匯入順序。
        Assert.Equal<GroupKey>(
            [new GroupKey.Host("P", "Z"), new GroupKey.Host("P", "Y"), new GroupKey.Host(null, null), new GroupKey.Host("Q", "Z")],
            groups.Select(g => g.Key));
        Assert.Equal([2, 1, 1, 1], groups.Select(g => g.Baseline.Requests));

        // 只選後面的來源時，順序仍以整個工作階段為準。
        groups = await GroupsAsync(Criteria(session, SourceScope.Of([47, 49])), GroupDimension.Host, GroupSort.ServerErrors);
        Assert.Equal<GroupKey>([new GroupKey.Host("P", "Z"), new GroupKey.Host("P", "Y")], groups.Select(g => g.Key));
    }

    [Fact]
    public async Task B3_missing_names_stay_apart_from_the_same_text()
    {
        var session = await ImportAsync(
        [
            File(1, [Row(1, 1)], new("P", null, null, HostEvidence.None)),
            File(2, [Row(2, 1)], new("P", "未指定主機", "未指定站台", HostEvidence.Manual)),
            File(3, [Row(3, 1)], new("P", "未指定主機", null, HostEvidence.Manual)),
        ]);

        Assert.Equal<(GroupKey, long)>(
            [(new GroupKey.Host("P", "未指定主機"), 2), (new GroupKey.Host("P", null), 1)],
            (await GroupsAsync(Criteria(session), GroupDimension.Host, GroupSort.ServerErrors)).Select(g => (g.Key, g.Baseline.Requests)));
        Assert.Equal<GroupKey>(
            [new GroupKey.Site("P", null, null), new GroupKey.Site("P", "未指定主機", "未指定站台"), new GroupKey.Site("P", "未指定主機", null)],
            (await GroupsAsync(Criteria(session), GroupDimension.Site, GroupSort.ServerErrors)).Select(g => g.Key));
    }

    [Fact]
    public async Task B3_special_urls_match_exactly()
    {
        string?[] uris =
        [
            "/it's", "/its", "/100%", "/100x", "/a_b", "/axb", "/Pay", "/pay", "/pay/", "/%70ay", "/\"; DROP TABLE requests; --", "/訂單😀", "", null,
            "NULL", " /pay", "/a\0b", "/a",
        ];
        var session = await ImportAsync([File(1, uris.Select((u, i) => Row(1, i + 1, u)))]);

        for (var index = 0; index < uris.Length; index++)
        {
            var filter = uris[index] is { } uri ? UriFilter.Exactly(uri) : UriFilter.Missing;
            var page = await Store.GetMatchesAsync(new(Criteria(session, uri: filter), 1, 50), default);
            Assert.Equal((index + 1L, uris[index]), (Assert.Single(page.Items).Key.LineNumber, page.Items[0].UriStem));
        }

        var groups = await GroupsAsync(Criteria(session), GroupDimension.Uri, GroupSort.ServerErrors, size: 4);
        Assert.Equal([.. uris.OfType<string>().Order(StringComparer.Ordinal), null], groups.Select(Uri));
    }

    [Fact]
    public async Task B4_statements_filter_before_paging_and_read_only_needed_columns()
    {
        var session = await ImportAsync(SampleData.M());
        var background = new AnalysisBackground(session.Id, SourceScope.All, UriFilter.Exactly("/api/orders"));
        var sql = new AnalysisSql(background, new(0, UtcTickRange.MaxEnd), StatusFilter.Class(5), [1, 5]);
        (string, object)[] page = [.. sql.Parameters, ("limit", 1L), ("offset", 0L)];

        var matches = Plan(sql.MatchPage, page);
        // 計畫由上而下列出，條件在 Top N 之下，也就是先篩選再取一頁。
        var beforePaging = matches[matches.IndexOf("Top N", StringComparison.Ordinal)..];
        Assert.Contains("uri_stem = '/api/orders'", beforePaging);
        Assert.Contains("status >= 500", beforePaging);
        Assert.Contains("source_id", beforePaging);
        string[] plans =
        [
            matches,
            Plan(sql.MatchCount, sql.Parameters),
            Plan(sql.Summary, sql.Parameters),
            Plan(sql.TimeSpan, sql.FilterParameters),
            Plan(sql.Buckets, [.. sql.Parameters, ("width", TimeSpan.TicksPerMinute), ("first", 0L)]),
            Plan(sql.GroupPage(GroupDimension.Uri, GroupSort.ErrorRate), page),
            Plan(sql.GroupPage(GroupDimension.Host, GroupSort.Matches),
                [.. page, ("group_sources", new List<int> { 1, 5 }), ("group_keys", new List<int> { 0, 1 })]),
        ];
        Assert.All(plans, plan =>
        {
            Assert.Contains("Seq Scan", plan);
            Assert.DoesNotContain("field_names", plan);
            Assert.DoesNotContain("field_values", plan);
            Assert.DoesNotContain("client_ip", plan);
        });

        string Plan(string text, IEnumerable<(string, object)> parameters) =>
            string.Join('\n', Raw(session.Id, "EXPLAIN " + text, [.. parameters]));
    }

    [Fact]
    public async Task B4_canceled_queries_leave_the_session_usable()
    {
        // 足以讓查詢在取消時仍在執行。
        const int count = 200_000;
        var session = await ImportAsync([File(1, Enumerable.Range(1, count).Select(n => Row(1, n, $"/{n}", time: n)))], batchSize: 50_000);
        var criteria = Criteria(session);
        Func<CancellationToken, Task>[] queries =
        [
            t => Store.GetSummaryAsync(criteria, t),
            t => Store.GetTrendAsync(new(criteria.Baseline.Background, StatusFilter.Any), t),
            t => Store.GetGroupsAsync(new(criteria, GroupDimension.Uri, GroupSort.ServerErrors, 1, 50), t),
            t => Store.GetMatchesAsync(new(criteria, 1, 50), t),
        ];

        foreach (var query in queries)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query(new(canceled: true)));
            using var cancellation = new CancellationTokenSource();
            var running = query(cancellation.Token);
            await cancellation.CancelAsync();
            try
            {
                await running;
            }
            catch (OperationCanceledException)
            {
                // 也可能在取消前已完成。執行中的陳述式會停止，另由 Canceled_query_stops_a_running_statement 驗證。
            }

            Assert.Equal(count, (await Store.GetSummaryAsync(criteria, default)).Baseline.Requests);
        }
    }

    /// <param name="api">四支 API。</param>
    /// <param name="pass">在第幾次讀取來源清單時停住。第 1 次為來源過濾，第 2 次為來源分組。</param>
    [Theory]
    [InlineData("summary", 1)]
    [InlineData("trend", 1)]
    [InlineData("groups", 1)]
    [InlineData("groups", 2)]
    [InlineData("matches", 1)]
    public async Task B4_sources_are_prepared_off_the_caller_and_stop_when_canceled(string api, int pass)
    {
        var session = await ImportAsync(SampleData.M());
        var stored = Store.Find(session.Id)!;
        var criteria = Criteria(session);
        using var sources = new PausingSources(session.Sources, pass);
        stored.Summary = session with { Sources = sources };
        using var cancellation = new CancellationTokenSource();

        // 在呼叫端同步準備時，這一行會停到逾時，且讀取的執行緒相同。
        var caller = Environment.CurrentManagedThreadId;
        Task running = api switch
        {
            "summary" => Store.GetSummaryAsync(criteria, cancellation.Token),
            "trend" => Store.GetTrendAsync(new(criteria.Baseline.Background, StatusFilter.Any), cancellation.Token),
            "groups" => Store.GetGroupsAsync(new(criteria, GroupDimension.Host, GroupSort.ServerErrors, 1, 50), cancellation.Token),
            _ => Store.GetMatchesAsync(new(criteria, 1, 50), cancellation.Token),
        };
        Assert.False(running.IsCompleted);
        Assert.True(sources.Paused.Wait(TimeSpan.FromSeconds(30)));
        Assert.NotEqual(caller, sources.Thread);
        await cancellation.CancelAsync();
        sources.Resume.Set();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        // 停住時正要交出第一個來源，取消後不再讀取其餘來源。
        Assert.Equal(1, sources.ReadInPass);

        stored.Summary = session;
        Assert.Equal(18, (await Store.GetSummaryAsync(criteria, default)).Baseline.Requests);
        Assert.Equal(5, (await Store.GetGroupsAsync(new(criteria, GroupDimension.Host, GroupSort.ServerErrors, 1, 50), default)).TotalCount);
    }

    /// <summary>第幾次列舉時停在第一個來源，等測試放行。</summary>
    private sealed class PausingSources(IReadOnlyList<SourceSummary> items, int pass) : IReadOnlyList<SourceSummary>, IDisposable
    {
        private int _passes;

        public ManualResetEventSlim Paused { get; } = new();

        public ManualResetEventSlim Resume { get; } = new();

        public int Thread { get; private set; }

        public int ReadInPass { get; private set; }

        public int Count => items.Count;

        public SourceSummary this[int index] => items[index];

        public IEnumerator<SourceSummary> GetEnumerator()
        {
            var pausing = ++_passes == pass;
            foreach (var item in items)
            {
                if (pausing && ReadInPass++ == 0)
                {
                    Thread = Environment.CurrentManagedThreadId;
                    Paused.Set();
                    Resume.Wait(TimeSpan.FromSeconds(10));
                }

                yield return item;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public void Dispose()
        {
            Paused.Dispose();
            Resume.Dispose();
        }
    }

    [Fact]
    public async Task B4_sessions_never_mix()
    {
        var first = await ImportAsync([File(1, [Row(1, 1, "/first")])]);
        var second = await ImportAsync([File(1, [Row(1, 1, "/second", 500), Row(1, 2, "/second", 500)])]);

        var match = Assert.Single((await Store.GetMatchesAsync(new(Criteria(first), 1, 50), default)).Items);
        Assert.Equal((first.Id, "/first"), (match.Key.Session, match.UriStem));
        Assert.Equal(2, (await Store.GetSummaryAsync(Criteria(second), default)).Baseline.Requests);

        await Store.ReleaseAsync(first.Id);

        foreach (var criteria in new[] { Criteria(first), Criteria(first with { Id = default }) })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Store.GetSummaryAsync(criteria, default));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => Store.GetTrendAsync(new(criteria.Baseline.Background, StatusFilter.Any), default));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => Store.GetGroupsAsync(new(criteria, GroupDimension.Uri, GroupSort.Matches, 1, 50), default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Store.GetMatchesAsync(new(criteria, 1, 50), default));
        }

        Assert.Equal(2, (await Store.GetSummaryAsync(Criteria(second), default)).Baseline.Requests);
    }

    private static string? Uri(GroupRow row) => Assert.IsType<GroupKey.Uri>(row.Key).Stem;
}
