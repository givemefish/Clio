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

    /// <summary>003C C1、C2：同一份資料經由分析頁的狀態操作，畫面文字與對帳表一致。</summary>
    [Fact]
    public Task C1_C2_analysis_page_matches_the_reconciliation_table() => UiThread.Run(async () =>
    {
        var picker = new FakePicker { Next = SampleT.Write(Logs) };
        var shell = new ShellViewModel(picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules, Store);
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
        foreach (var (row, file) in shell.Preparation!.Rows.Zip(SampleT.Files))
        {
            (row.Environment, row.Host, row.Site) = (file.Attribution.Environment!, file.Attribution.Host!, file.Attribution.Site!);
        }

        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Results);
        var explorer = shell.Explorer!;
        explorer.Tab = ExplorerTab.Analysis;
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
