using Clio.Application;
using Clio.Application.Tests;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>003B B1：樣本 T 經實際檔案、解析器、遮罩與 DuckDB 後，逐項對帳。預期值來自任務書。</summary>
public sealed class AnalysisTests : ImportFixture
{
    private static readonly UtcTickRange SecondMinute = new(SampleT.At("10:01:00"), SampleT.At("10:02:00"));

    private async Task<SessionSummary> ImportTAsync()
    {
        var preparation = await PrepareAsync([.. SampleT.Write(Logs)]);
        var sources = preparation.Sources
            .Zip(SampleT.Files, (source, file) => source with { Id = file.Id, Attribution = file.Attribution, IsSiteManual = true })
            .ToList();
        var session = (await ImportAsync(new ImportRequest(sources, []))).Session;
        Assert.Equal(SampleT.Session(session.Id).Sources, session.Sources);
        return session;
    }

    private static AnalysisCriteria Criteria(
        SessionSummary session, UtcTickRange? period = null, StatusFilter? status = null, SourceScope? sources = null, UriFilter? uri = null) =>
        new(new(new(session.Id, sources ?? SourceScope.All, uri ?? UriFilter.Any), period), status ?? StatusFilter.Any);

    private async Task AssertAsync(SampleTotals expected, AnalysisCriteria criteria)
    {
        var summary = await Store.GetSummaryAsync(criteria, default);

        Assert.Equal(
            new AnalysisSummary(
                new(expected.Requests, new(expected.ServerErrors, expected.WithStatus)),
                new(expected.Matches, new(expected.P95, expected.P95Samples),
                    new(expected.Sent, expected.SentSamples), new(expected.Received, expected.ReceivedSamples))),
            summary);
        Assert.Equal(expected.Matches, (await Store.GetMatchesAsync(new(criteria, 1, 1), default)).TotalCount);
    }

    private async Task<List<(GroupKey, long, long, long, long)>> GroupsAsync(AnalysisCriteria criteria, GroupDimension dimension)
    {
        var page = await Store.GetGroupsAsync(new(criteria, dimension, GroupSort.ServerErrors, 1, 50), default);
        Assert.Equal(page.Items.Count, page.TotalCount);
        return [.. page.Items.Select(r => (r.Key, r.Baseline.Requests, r.Baseline.Errors.WithStatus, r.Baseline.Errors.ServerErrors, r.Matches))];
    }

    private async Task<List<(int, long)>> KeysAsync(AnalysisCriteria criteria, int size = 1)
    {
        var keys = new List<(int, long)>();
        for (var number = 1; ; number++)
        {
            var page = await Store.GetMatchesAsync(new(criteria, number, size), default);
            Assert.All(page.Items, r => Assert.Equal(criteria.Baseline.Background.Session, r.Key.Session));
            if (page.Items.Count == 0)
            {
                Assert.Equal(keys.Count, page.TotalCount);
                return keys;
            }

            keys.AddRange(page.Items.Select(r => (r.Key.SourceId, r.Key.LineNumber)));
        }
    }

    [Fact]
    public async Task B1_summaries_match_the_reconciliation_table()
    {
        var session = await ImportTAsync();

        await AssertAsync(SampleT.All, Criteria(session));
        await AssertAsync(SampleT.Timed, Criteria(session, new(0, UtcTickRange.MaxEnd)));
        await AssertAsync(SampleT.SecondMinute, Criteria(session, SecondMinute));
        await AssertAsync(SampleT.SecondMinuteWeb01, Criteria(session, SecondMinute, sources: SourceScope.Of([SampleT.A])));
        await AssertAsync(SampleT.SecondMinuteWeb02, Criteria(session, SecondMinute, sources: SourceScope.Of([SampleT.B])));
        await AssertAsync(SampleT.SecondMinuteErrors, Criteria(session, SecondMinute, StatusFilter.Class(5)));

        // 未知來源不擴張範圍。
        await AssertAsync(SampleT.SecondMinuteWeb02, Criteria(session, SecondMinute, sources: SourceScope.Of([SampleT.B, 99])));
        var none = new SampleTotals(0, 0, 0, 0, null, 0, null, 0, null, 0);
        await AssertAsync(none, Criteria(session, sources: SourceScope.Of([99])));
        await AssertAsync(none, Criteria(session, sources: SourceScope.None));
        await AssertAsync(none, Criteria(session, new(0, 1)));
    }

    [Fact]
    public async Task B1_status_filters_keep_the_baseline()
    {
        var session = await ImportTAsync();

        // 分別為 B2、A5、B3，以及沒有符合的 404。
        await AssertAsync(new(4, 2, 3, 1, 300, 1, 400, 1, 40, 1), Criteria(session, SecondMinute, StatusFilter.Code(500)));
        await AssertAsync(new(8, 3, 7, 1, null, 0, 0, 1, null, 0), Criteria(session, status: StatusFilter.Class(4)));
        await AssertAsync(new(8, 3, 7, 1, null, 0, 100, 1, 10, 1), Criteria(session, status: StatusFilter.Missing));
        await AssertAsync(new(4, 2, 3, 0, null, 0, null, 0, null, 0), Criteria(session, SecondMinute, StatusFilter.Code(404)));
    }

    [Fact]
    public async Task B1_minutes_keep_every_bucket_and_the_background_ratio()
    {
        var session = await ImportTAsync();
        var background = Criteria(session).Baseline.Background;

        var trend = await Store.GetTrendAsync(new(background, StatusFilter.Code(500)), default);

        Assert.Equal((TimeSpan.TicksPerMinute, 4, SampleT.MissingTime), (trend.Layout!.Width, trend.Layout.Count, trend.MissingTime));
        Assert.Equal(SampleT.Minutes.Select(m => (SampleT.At(m.Start), m.Requests)), trend.Buckets.Select(b => (b.Range.Start, b.Background.Requests)));
        Assert.Equal([0, 1, 0, 0], trend.Buckets.Select(b => b.Matches.Requests));
        Assert.Equal([new(0, 1), new(2, 3), new(0, 1), new(0, 1)], trend.Buckets.Select(b => b.Background.Errors));
        Assert.Equal(new MatchMetrics(1, new(300, 1), new(400, 1), new(40, 1)), trend.Buckets[1].Matches);
        Assert.Equal(MatchMetrics.None, trend.Buckets[0].Matches);

        trend = await Store.GetTrendAsync(new(background, StatusFilter.Any), default);
        Assert.Equal(
            [
                new MatchMetrics(1, new(0, 1), new(100, 1), new(10, 1)), new(4, new(900, 3), new(700, 3), new(70, 4)),
                new(1, new(200, 1), new(500, 1), new(50, 1)), new(1, P95Latency.None, new(0, 1), ByteTotal.None),
            ],
            trend.Buckets.Select(b => b.Matches));

        // B 從 10:01 開始。/cart 只在 10:02 與 10:03。
        trend = await Store.GetTrendAsync(new(background with { Sources = SourceScope.Of([SampleT.B]) }, StatusFilter.Any), default);
        Assert.Equal([2, 1], trend.Buckets.Select(b => b.Background.Requests));
        trend = await Store.GetTrendAsync(new(background with { Uri = UriFilter.Exactly("/cart") }, StatusFilter.Any), default);
        Assert.Equal((SampleT.At("10:02:00"), 2, 0), (trend.Buckets[0].Range.Start, trend.Buckets.Count, trend.MissingTime));

        // A 在 10:02 沒有請求，該桶仍保留。
        trend = await Store.GetTrendAsync(new(background with { Sources = SourceScope.Of([SampleT.A]) }, StatusFilter.Any), default);
        Assert.Equal([1, 2, 0, 1], trend.Buckets.Select(b => b.Background.Requests));
        Assert.Equal((MatchMetrics.None, false), (trend.Buckets[2].Matches, trend.Buckets[2].Background.Errors.IsKnown));

        // C 全部缺時，以及完全沒有請求。
        trend = await Store.GetTrendAsync(new(background with { Sources = SourceScope.Of([SampleT.C]) }, StatusFilter.Any), default);
        Assert.Equal((null, 0, 1), (trend.Layout, trend.Buckets.Count, trend.MissingTime));
        trend = await Store.GetTrendAsync(new(background with { Sources = SourceScope.None }, StatusFilter.Any), default);
        Assert.Equal((null, 0, 0), (trend.Layout, trend.Buckets.Count, trend.MissingTime));
    }

    [Fact]
    public async Task B1_groups_match_the_reconciliation_table()
    {
        var session = await ImportTAsync();
        var web01 = new GroupKey.Host("正式", "WEB01");
        var web02 = new GroupKey.Host("正式", "WEB02");
        var test01 = new GroupKey.Host("測試", "WEB01");

        // 欄位依序為基準、有狀態、5xx、符合。
        Assert.Equal([(web01, 2, 2, 1, 2), (web02, 2, 1, 1, 2)], await GroupsAsync(Criteria(session, SecondMinute), GroupDimension.Host));
        Assert.Equal([(web01, 2, 2, 1, 0), (web02, 2, 1, 1, 1)],
            await GroupsAsync(Criteria(session, SecondMinute, StatusFilter.Code(500)), GroupDimension.Host));
        Assert.Equal([(web01, 4, 4, 1, 4), (web02, 3, 2, 1, 3), (test01, 1, 1, 1, 1)], await GroupsAsync(Criteria(session), GroupDimension.Host));
        Assert.Equal(
            [
                (new GroupKey.Site("正式", "WEB01", "商城"), 3, 3, 1, 3), (new GroupKey.Site("正式", "WEB02", "商城"), 2, 1, 1, 2),
                (new GroupKey.Site("測試", "WEB01", "商城"), 1, 1, 1, 1),
            ],
            await GroupsAsync(Criteria(session, uri: UriFilter.Exactly("/pay")), GroupDimension.Site));
        Assert.Equal([(new GroupKey.Uri("/pay"), 6, 5, 3, 6), (new GroupKey.Uri("/cart"), 2, 2, 0, 2)],
            await GroupsAsync(Criteria(session), GroupDimension.Uri));
        Assert.Equal([(test01, 1, 1, 1, 1)], await GroupsAsync(Criteria(session, sources: SourceScope.Of([SampleT.C, 99])), GroupDimension.Host));
        Assert.Empty(await GroupsAsync(Criteria(session, sources: SourceScope.None), GroupDimension.Host));
    }

    [Fact]
    public async Task B1_matches_page_one_by_one_and_issues_follow_sources_only()
    {
        var session = await ImportTAsync();

        Assert.Equal([(SampleT.A, 3), (SampleT.B, 2)], await KeysAsync(Criteria(session, SecondMinute, StatusFilter.Class(5))));
        Assert.Equal([(SampleT.B, 2)], await KeysAsync(Criteria(session, SecondMinute, StatusFilter.Code(500))));
        Assert.Equal([(SampleT.B, 3)], await KeysAsync(Criteria(session, status: StatusFilter.Missing)));
        Assert.Equal([(SampleT.A, 5)], await KeysAsync(Criteria(session, status: StatusFilter.Class(4))));
        Assert.Equal([(SampleT.A, 3), (SampleT.B, 2), (SampleT.C, 2)], await KeysAsync(Criteria(session, status: StatusFilter.Class(5))));
        Assert.Empty(await KeysAsync(Criteria(session, sources: SourceScope.Of([99]))));

        // 第二分鐘的最後一 tick 只有 A4，10:02:00 的 B4 屬於下一分鐘。
        Assert.Equal([(SampleT.A, 4)], await KeysAsync(Criteria(session, new(SecondMinute.End - 1, SecondMinute.End))));
        Assert.Equal([(SampleT.A, 3), (SampleT.B, 2), (SampleT.B, 3), (SampleT.A, 4)], await KeysAsync(Criteria(session, SecondMinute)));
        Assert.Equal([(SampleT.B, 4)], await KeysAsync(Criteria(session, new(SecondMinute.End, SecondMinute.End + 1))));

        // 未設定條件時與 002 的清單相同。
        var requests = await Store.GetRequestsAsync(new(session.Id, SourceScope.All, 1, 200), default);
        Assert.Equal(requests.Items, (await Store.GetMatchesAsync(new(Criteria(session), 1, 200), default)).Items);

        Assert.Equal(1, (await Store.GetIssuesAsync(new(session.Id, SourceScope.All, 1, 200), default)).TotalCount);
        Assert.Equal(0, (await Store.GetIssuesAsync(new(session.Id, SourceScope.Of([SampleT.B]), 1, 200), default)).TotalCount);
    }

    private async Task<ExplorerViewModel> OpenAsync(IReadOnlyList<string> paths, params (string? Environment, string? Host, string? Site)[] names)
    {
        var picker = new FakePicker { Next = paths };
        var shell = new ShellViewModel(picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules, Store);
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
        foreach (var (row, name) in shell.Preparation!.Rows.Zip(names))
        {
            (row.Environment, row.Host, row.Site) = (name.Environment ?? "", name.Host ?? "", name.Site ?? "");
        }

        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Results);
        shell.Explorer!.Tab = ExplorerTab.Analysis;
        return shell.Explorer;
    }

    private Task<ExplorerViewModel> OpenTAsync() => OpenAsync(
        SampleT.Write(Logs), [.. SampleT.Files.Select(f => (f.Attribution.Environment, f.Attribution.Host, f.Attribution.Site))]);

    private static async Task<List<string>> GroupsAsync(AnalysisViewModel analysis)
    {
        await UiThread.Until(() => analysis is { IsLoading: false, Groups.Panel.IsReady: true });
        return [.. analysis.Groups.Rows.Select(r => $"{r.Name}｜{r.Baseline}｜{r.WithStatus}｜{r.ServerErrors}｜{r.ErrorRate}｜{r.Matches}")];
    }

    private static async Task ApplyAsync(AnalysisViewModel analysis, string name)
    {
        await GroupsAsync(analysis);
        analysis.Groups.Selected = analysis.Groups.Rows.Single(r => r.Name == name);
        analysis.ApplyGroupCommand.Execute();
        await GroupsAsync(analysis);
    }

    /// <summary>003D D1、D2：任務書的逐步縮小範圍與還原。</summary>
    [Fact]
    public Task D1_D2_narrowing_and_back_match_the_task() => UiThread.Run(async () =>
    {
        var explorer = await OpenTAsync();
        var analysis = explorer.Analysis!;
        // 全時段下正式與測試的 WEB01 分列。
        List<string> all = ["正式 / WEB01｜4｜4｜1｜25.00%｜4", "正式 / WEB02｜3｜2｜1｜50.00%｜3", "測試 / WEB01｜1｜1｜1｜100.00%｜1"];
        Assert.Equal(all, await GroupsAsync(analysis));
        analysis.Groups.SortIndex = (int)GroupSort.ErrorRate;
        Assert.Equal([all[2], all[1], all[0]], await GroupsAsync(analysis));
        analysis.Groups.SortIndex = 0;

        analysis.EditPeriodCommand.Execute();
        (analysis.StartText, analysis.EndText) = ("2026-08-01 10:01:00", "2026-08-01 10:02:00");
        analysis.ApplyPeriodCommand.Execute();
        analysis.OnlyServerErrorsCommand.Execute();
        analysis.Groups.IsByUri = true;
        Assert.Equal(["/pay｜4｜3｜2｜66.67%｜2"], await GroupsAsync(analysis));
        Assert.Equal(("2", "66.67%"), (analysis.SummaryItems[0].Value, analysis.SummaryItems[1].Value));

        await ApplyAsync(analysis, "/pay");
        analysis.Groups.IsByHost = true;
        List<string> hosts = ["正式 / WEB01｜2｜2｜1｜50.00%｜1", "正式 / WEB02｜2｜1｜1｜100.00%｜1"];
        Assert.Equal(hosts, await GroupsAsync(analysis));

        analysis.StatusIndex = 7;
        analysis.StatusCodeText = "500";
        analysis.ApplyCommand.Execute();
        List<string> only500 = ["正式 / WEB01｜2｜2｜1｜50.00%｜0", hosts[1]];
        Assert.Equal(only500, await GroupsAsync(analysis));

        await ApplyAsync(analysis, "正式 / WEB02");
        Assert.Equal([hosts[1]], await GroupsAsync(analysis));
        // 請求筆數套用分析條件，解析問題只依來源。
        Assert.Equal((1, 3, 0), (explorer.RequestCount, explorer.Selection.RequestCount, explorer.IssueCount));

        analysis.BackCommand.Execute();
        Assert.Equal(only500, await GroupsAsync(analysis));
        analysis.BackCommand.Execute();
        Assert.Equal(["/pay｜4｜3｜2｜66.67%｜2"], await GroupsAsync(analysis));
        Assert.Equal((false, true, "/pay"), (analysis.HasUri, analysis.HasPeriod, analysis.Groups.SelectedName));

        // 沒有有效狀態時比例未知。
        analysis.ClearConditionsCommand.Execute();
        analysis.EditPeriodCommand.Execute();
        (analysis.StartText, analysis.EndText) = ("2026-08-01 10:01:15", "2026-08-01 10:01:16");
        analysis.ApplyPeriodCommand.Execute();
        analysis.Groups.IsByHost = true;
        Assert.Equal(["正式 / WEB02｜1｜0｜0｜—｜1"], await GroupsAsync(analysis));
    });

    /// <summary>同名站台、缺站台、缺 URL 與同站台多檔。</summary>
    [Fact]
    public Task D2_sites_merge_files_and_keep_missing_names_apart() => UiThread.Run(async () =>
    {
        const string fields = "#Fields: cs-uri-stem sc-status\n";
        string[] paths =
        [
            Write("1.log", fields + "/a 500\n- 500"), Write("2.log", fields + "/a 200"), Write("3.log", fields + "/b 200"),
            Write("4.log", fields + "/A 200"), Write("5.log", fields + "/a%2Fb 404"),
        ];
        var explorer = await OpenAsync(paths, ("正式", "WEB01", "Shop"), ("正式", "web01", "SHOP"), ("正式", "WEB02", "Shop"),
            ("正式", "WEB01", null), ("正式", "WEB01", "未指定站台"));
        var analysis = explorer.Analysis!;
        analysis.Groups.IsBySite = true;
        Assert.Equal(
            ["正式 / WEB01 / Shop｜3｜3｜2｜66.67%｜3", "正式 / WEB02 / Shop｜1｜1｜0｜0.00%｜1", "正式 / WEB01 / 未指定站台｜1｜1｜0｜0.00%｜1", "正式 / WEB01 / 未指定站台｜1｜1｜0｜0.00%｜1"],
            await GroupsAsync(analysis));

        // 先取消第二個檔案，套用站台時不會把它加回來。
        explorer.Selection.Root.Children[0].Children[0].Children[0].Children[1].ToggleCommand.Execute();
        await ApplyAsync(analysis, "正式 / WEB01 / Shop");
        Assert.Equal((2, "正式 / WEB01 / Shop｜2｜2｜2｜100.00%｜2"), (explorer.RequestCount, Assert.Single(await GroupsAsync(analysis))));
        analysis.BackCommand.Execute();
        analysis.Groups.IsByUri = true;
        Assert.Equal(["（未記錄 URL）", "/A", "/a", "/a%2Fb", "/b"], (await GroupsAsync(analysis)).Select(r => r.Split('｜')[0]).Order(StringComparer.Ordinal).OrderBy(n => n[0] == '/'));
        await ApplyAsync(analysis, "（未記錄 URL）");
        Assert.Equal(["（未記錄 URL）｜1｜1｜1｜100.00%｜1"], await GroupsAsync(analysis));
    });

    [Theory]
    [InlineData(GroupSort.ServerErrors)]
    [InlineData(GroupSort.ErrorRate)]
    [InlineData(GroupSort.Matches)]
    public Task D3_every_group_appears_once_across_pages(GroupSort sort) => UiThread.Run(async () =>
    {
        // 第 n 個 URL 有 1 + n % 3 筆，其中 n % 2 筆為 500。
        var lines = Enumerable.Range(0, 134).SelectMany(n => Enumerable.Range(0, 1 + n % 3).Select(i => $"/p/{n:000} {(i < n % 2 ? 500 : 200)}"));
        var analysis = (await OpenAsync([Write("many.log", "#Fields: cs-uri-stem sc-status\n" + string.Join('\n', lines))])).Analysis!;
        analysis.Groups.IsByUri = true;
        analysis.Groups.SortIndex = (int)sort;
        var (sizes, names) = (new List<int>(), new List<string>());
        for (var page = 1; page <= 3; page++)
        {
            await GroupsAsync(analysis);
            sizes.Add(analysis.Groups.Rows.Count);
            names.AddRange(analysis.Groups.Rows.Select(r => r.Name));
            analysis.Groups.NextPageCommand.Execute();
        }

        var expected = Enumerable.Range(0, 134).Select(n => (Name: $"/p/{n:000}", Count: 1 + n % 3, Errors: n % 2))
            .OrderByDescending(g => sort switch { GroupSort.ServerErrors => g.Errors, GroupSort.ErrorRate => (double)g.Errors / g.Count, _ => g.Count })
            .ThenByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.Ordinal).Select(g => g.Name);
        Assert.Equal([50, 50, 34], sizes);
        Assert.Equal(expected, names);
    });

    /// <summary>003C C1、C2：同一份資料經由分析頁的狀態操作，畫面文字與對帳表一致。</summary>
    [Fact]
    public Task C1_C2_analysis_page_matches_the_reconciliation_table() => UiThread.Run(async () =>
    {
        var explorer = await OpenTAsync();
        var analysis = explorer.Analysis!;
        async Task<string> Summary()
        {
            await UiThread.Until(() => analysis is { IsLoading: false, Summary.IsReady: true, Trend.IsReady: true });
            return string.Join("｜", analysis.SummaryItems.Select(i => $"{i.Value}；{i.Detail}"));
        }

        Assert.Equal("8；基準 8 筆｜42.86%；3 / 7 筆有狀態｜1；筆，不列入比例｜900 ms；6 筆樣本｜1,900 B；7 筆樣本｜190 B；7 筆樣本", await Summary());
        Assert.Equal("每桶 1 分鐘　背景 8 筆，缺時 1 筆未入圖", analysis.TrendText);
        Assert.Equal(["1", "4", "1", "1"], analysis.Rows.Select(r => r.Requests));
        Assert.Equal(["0.00%（0 / 1）", "66.67%（2 / 3）", "0.00%（0 / 1）", "0.00%（0 / 1）"], analysis.Rows.Select(r => r.ErrorRate));
        Assert.Equal(["0 ms（1）", "900 ms（3）", "200 ms（1）", "—（0）"], analysis.Rows.Select(r => r.Latency));
        Assert.Equal(["100 B（1）", "700 B（3）", "500 B（1）", "0 B（1）"], analysis.Rows.Select(r => r.Sent));
        Assert.Equal(["10 B（1）", "70 B（4）", "50 B（1）", "—（0）"], analysis.Rows.Select(r => r.Received));

        const string second = "4；基準 4 筆｜66.67%；2 / 3 筆有狀態｜1；筆，不列入比例｜900 ms；3 筆樣本｜700 B；3 筆樣本｜70 B；4 筆樣本";
        analysis.MoveTo(1, extend: false);
        analysis.CommitSelection();
        Assert.Equal(second, await Summary());
        explorer.TimeZone.SelectedIndex = 0;
        Assert.Equal(second, await Summary());

        analysis.OnlyServerErrorsCommand.Execute();
        Assert.Equal("2；基準 4 筆｜66.67%；2 / 3 筆有狀態｜1；筆，不列入比例｜900 ms；2 筆樣本｜600 B；2 筆樣本｜60 B；2 筆樣本", await Summary());
        Assert.Equal(["0", "2", "0", "0"], analysis.Rows.Select(r => r.Requests));
        Assert.Equal(["1", "4", "1", "1"], analysis.Rows.Select(r => r.Background));
        Assert.Equal("66.67%（2 / 3）", analysis.Rows[1].ErrorRate);

        // 區間只含 A4 的一個 tick。
        analysis.RemoveStatusCommand.Execute();
        await Summary();
        analysis.EditPeriodCommand.Execute();
        analysis.StartText = "2026-08-01 10:01:59.9999999";
        analysis.ApplyPeriodCommand.Execute();
        Assert.Equal("1；基準 1 筆｜0.00%；0 / 1 筆有狀態｜0；筆，不列入比例｜100 ms；1 筆樣本｜—；0 筆樣本｜0 B；1 筆樣本", await Summary());

        // 只剩全缺時的 C。
        explorer.Selection.Root.Children.Single(n => n.Name == "正式").ToggleCommand.Execute();
        Assert.StartsWith("0；基準 0 筆", await Summary());
        Assert.True(analysis.HasNoTimes);
        analysis.ClearPeriodCommand.Execute();
        Assert.Equal("1；基準 1 筆｜100.00%；1 / 1 筆有狀態｜0；筆，不列入比例｜800 ms；1 筆樣本｜600 B；1 筆樣本｜60 B；1 筆樣本", await Summary());

        explorer.Selection.ClearFilterCommand.Execute();
        analysis.UriText = "/cart";
        analysis.ApplyCommand.Execute();
        Assert.StartsWith("2；基準 2 筆｜0.00%；0 / 2", await Summary());
        analysis.UriText = "/Cart";
        analysis.ApplyCommand.Execute();
        Assert.StartsWith("0；基準 0 筆｜—；0 / 0", await Summary());
    });
}
