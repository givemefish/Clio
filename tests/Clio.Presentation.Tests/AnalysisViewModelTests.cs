using Clio.Application;
using Clio.Application.Tests;
using Clio.Demo;

namespace Clio.Presentation.Tests;

/// <summary>003C 的條件、框選、查詢順序與文字。統計值由測試提供，真實 DuckDB 的對帳在 Clio.Import.Tests。</summary>
public partial class AnalysisViewModelTests
{
    private static readonly SessionId Session = new(Guid.NewGuid());
    private static readonly UtcTickRange SecondMinute = new(SampleT.At("10:01:00"), SampleT.At("10:02:00"));

    private readonly ManualAnalysis _queries = new();
    private readonly ManualImporter _importer = new();
    private ShellViewModel _shell = null!;

    private ExplorerViewModel Explorer => _shell.Explorer!;

    private AnalysisViewModel Analysis => Explorer.Analysis!;

    private ExplorerViewModel Open(bool activate = true, TimeZoneInfo? zone = null)
    {
        SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
        var demo = Create.InstantDemo();
        _shell = new(new FakePicker { Next = [DemoPath.Create(DemoScenario.MultiHost, false)] }, demo, _importer, demo,
            zone ?? Create.Taipei, analysis: _queries);
        Import(Session);
        if (activate)
        {
            Explorer.Tab = ExplorerTab.Analysis;
        }

        return Explorer;
    }

    private void Import(SessionId session)
    {
        StartImport();
        _importer.Finish(new ImportOutcome.Completed(SampleT.Session(session)));
    }

    private void StartImport()
    {
        _shell.OpenFilesCommand.Execute();
        _shell.StartImportCommand.Execute();
        Assert.Equal(ShellPhase.Importing, _shell.Phase);
    }

    private static AnalysisSummary Totals(long requests = 8, long matches = 8) => new(
        new(requests, new(Math.Min(3, requests), Math.Min(7, requests))),
        new(matches, matches == 0 ? P95Latency.None : new(900, 1), ByteTotal.None, matches == 0 ? ByteTotal.None : new(0, 1)));

    private static Trend Minutes() => TrendOf(SampleT.Minutes.Select(m => SampleT.At(m.Start)).ToArray(), SampleT.MissingTime);

    /// <summary>每個時間各一筆請求。</summary>
    private static Trend TrendOf(long[] times, long missing = 0)
    {
        var layout = times.Length == 0 ? null : BucketLayout.Create(times.Min(), times.Max());
        return new(layout, [.. Enumerable.Range(0, layout?.Count ?? 0).Select(i =>
        {
            var count = times.LongCount(layout![i].Contains);
            return new TrendBucket(layout[i], new(count, new(0, count)), new(count, P95Latency.None, ByteTotal.None, ByteTotal.None));
        })], missing);
    }

    private void Reply()
    {
        _queries.Trends[^1].Result.TrySetResult(Minutes());
        _queries.Summaries[^1].Result.TrySetResult(Totals());
    }

    [Fact]
    public void C1_analysis_is_queried_only_when_first_opened()
    {
        Open(activate: false);
        Assert.Equal((true, ExplorerTab.Requests), (Explorer.HasAnalysis, Explorer.Tab));
        Assert.Empty(_queries.Trends);

        Explorer.Tab = ExplorerTab.Analysis;
        Assert.Equal((1, 1), (_queries.Trends.Count, _queries.Summaries.Count));
        Assert.Equal((true, false, false), (Analysis.IsLoading, Explorer.IsLoading, Explorer.IsPageEmpty));
        Reply();
        Assert.Equal(4, Analysis.Rows.Count);
        Assert.Equal("每桶 1 分鐘　背景 5 筆，缺時 1 筆未入圖", Analysis.TrendText);

        Explorer.Tab = ExplorerTab.Requests;
        Explorer.Tab = ExplorerTab.Analysis;
        Assert.Equal((1, 1), (_queries.Trends.Count, _queries.Summaries.Count));

        // 在其他頁籤改變來源，回來才查一次。
        Explorer.Tab = ExplorerTab.Requests;
        Explorer.Selection.Root.Children[0].ToggleCommand.Execute();
        Explorer.Selection.Root.Children[0].ToggleCommand.Execute();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Assert.Equal((1, 0), (_queries.Trends.Count, Analysis.Rows.Count));
        Explorer.Tab = ExplorerTab.Analysis;
        Assert.Equal(2, _queries.Trends.Count);
        Assert.Equal([1, 2], _queries.Trends[^1].Query.Background.Sources.Ids!);
    }

    [Fact]
    public void Without_a_query_service_there_is_no_analysis()
    {
        var demo = Create.InstantDemo();
        SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
        _shell = new(new FakePicker { Next = [DemoPath.Create(DemoScenario.MultiHost, false)] }, demo, _importer, demo, Create.Taipei);
        Import(Session);
        Assert.Equal((false, null, ""), (Explorer.HasAnalysis, Explorer.Analysis, Explorer.ListScopeText));
    }

    [Fact]
    public void C1_url_and_status_apply_and_clear_independently()
    {
        Open();
        Reply();
        Analysis.UriText = "/pay";
        Assert.Equal((true, false, 1), (Analysis.HasPendingConditions, Analysis.HasUri, _queries.Trends.Count));
        Analysis.ApplyCommand.Execute();
        Assert.Equal((UriFilter.Exactly("/pay"), StatusFilter.Any), Last());
        Assert.Equal(("URL：/pay", false), (Analysis.UriTag, Analysis.HasPendingConditions));

        Analysis.StatusIndex = 5;
        Analysis.ApplyCommand.Execute();
        Assert.Equal((UriFilter.Exactly("/pay"), StatusFilter.Class(5)), Last());
        Assert.Equal("狀態：5xx", Analysis.StatusTag);
        Assert.False(Analysis.OnlyServerErrorsCommand.CanExecute());

        Analysis.RemoveUriCommand.Execute();
        Assert.Equal((UriFilter.Any, StatusFilter.Class(5)), Last());
        Assert.Equal("", Analysis.UriText);

        // 移除標籤不影響另一欄尚未套用的輸入。
        Analysis.UriText = "/cart";
        Analysis.RemoveStatusCommand.Execute();
        Assert.Equal((UriFilter.Any, StatusFilter.Any), Last());
        Assert.Equal(("/cart", 0), (Analysis.UriText, Analysis.StatusIndex));

        foreach (var (index, status) in new[] { (6, StatusFilter.Missing), (1, StatusFilter.Class(1)), (4, StatusFilter.Class(4)) })
        {
            Analysis.StatusIndex = index;
            Analysis.ApplyCommand.Execute();
            Assert.Equal((UriFilter.Exactly("/cart"), status), Last());
        }

        // 原字串比對，不修剪、不解碼。
        Analysis.UriText = " /A%20b/ ";
        Analysis.ApplyCommand.Execute();
        Assert.Equal(UriFilter.Exactly(" /A%20b/ "), Last().Item1);

        var count = _queries.Trends.Count;
        Analysis.ApplyCommand.Execute();
        Assert.Equal(count, _queries.Trends.Count);
    }

    [Theory]
    [InlineData("99", false)]
    [InlineData("", false)]
    [InlineData("5xx", false)]
    [InlineData("+50", false)]
    [InlineData("100", true)]
    [InlineData("503", true)]
    [InlineData("999", true)]
    public void Status_code_must_have_three_digits(string text, bool valid)
    {
        Open();
        Reply();
        Analysis.StatusIndex = 7;
        Analysis.StatusCodeText = text;
        Analysis.ApplyCommand.Execute();
        Assert.Equal((valid, valid, valid ? 2 : 1), (Analysis.StatusError is null, Analysis.HasStatus, _queries.Trends.Count));
        if (valid)
        {
            Assert.Equal((StatusFilter.Code(int.Parse(text)), $"狀態：{text}"), (Last().Item2, Analysis.StatusTag));
        }
        else
        {
            Assert.True(Analysis.Summary.IsReady);
            Analysis.ClearConditionsCommand.Execute();
            Assert.Equal((0, null), (Analysis.StatusIndex, Analysis.StatusError));
        }
    }

    [Fact]
    public void C2_reversed_drag_cancel_and_single_bucket()
    {
        Open();
        Reply();
        Analysis.MoveTo(2, extend: false);
        Assert.Null(Analysis.PreviewBuckets);
        Analysis.MoveTo(1, extend: true);
        Analysis.MoveTo(0, extend: true);
        Assert.Equal((0, 2), Analysis.PreviewBuckets);
        Assert.StartsWith("預覽 2026-08-01 10:00:00 ≤ UTC < 2026-08-01 10:03:00", Analysis.Readout);
        Assert.False(Analysis.HasPeriod);

        Assert.True(Analysis.CancelSelection());
        Assert.False(Analysis.CancelSelection());
        Assert.Equal((null, 2, 1), (Analysis.PreviewBuckets, Analysis.CurrentIndex, _queries.Summaries.Count));

        Analysis.MoveTo(2, extend: false);
        Analysis.MoveTo(1, extend: true);
        Analysis.CommitSelection();
        Assert.Equal(new UtcTickRange(SampleT.At("10:01:00"), SampleT.At("10:03:00")), Period);
        Assert.Equal((1, 2), Analysis.SelectedBuckets);

        // 只改時段不重查圖。
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        Assert.Equal((SecondMinute, (1, 1), 1, 3), (Period, Analysis.SelectedBuckets!.Value, _queries.Trends.Count, _queries.Summaries.Count));
        Assert.Equal("2026-08-01 10:01:00 ≤ UTC < 2026-08-01 10:02:00", Analysis.PeriodText);
        Assert.Equal("2026-08-01 18:01:00 至 18:02:00 UTC+08:00。", Analysis.PeriodNote);

        // 超出首尾時停在邊界。
        Analysis.MoveTo(99, extend: false);
        Assert.Equal(3, Analysis.CurrentIndex);
        Analysis.MoveTo(-5, extend: false);
        Assert.Equal(0, Analysis.CurrentIndex);
    }

    [Fact]
    public void C2_typed_utc_period_reports_the_wrong_field_and_keeps_the_result()
    {
        Open();
        Reply();
        Analysis.EditPeriodCommand.Execute();
        Assert.Equal(("2026-08-01 10:00:00", "2026-08-01 10:04:00"), (Analysis.StartText, Analysis.EndText));

        void Expect(string start, string end, bool startError, bool endError)
        {
            (Analysis.StartText, Analysis.EndText) = (start, end);
            Assert.Equal((null, null), (Analysis.StartError, Analysis.EndError));
            Analysis.ApplyPeriodCommand.Execute();
            Assert.Equal((startError, endError, true), (Analysis.StartError is not null, Analysis.EndError is not null, Analysis.IsEditingPeriod));
            Assert.Equal((false, 1, true), (Analysis.HasPeriod, _queries.Summaries.Count, Analysis.Summary.IsReady));
        }

        Expect("昨天", "2026-08-01 10:02:00", true, false);
        Expect("2026-08-01 10:01:00", "2026-02-30 10:02:00", false, true);
        Expect("2026-08-01 10:01:00", "2026-08-01 10:01:00", false, true);
        Expect("2026-08-01 10:02:00", "2026-08-01 10:01:00", false, true);
        Expect("2026-08-01 10:01:00+08:00", "2026-08-01 10:02:00.12345678", true, true);
        Expect("9999-12-31 24:00:00", "9999-12-31 24:00:00", true, false);

        // 只含 A4 的一個 tick。
        (Analysis.StartText, Analysis.EndText) = (" 2026-08-01T10:01:59.9999999Z", "2026-08-01 10:02");
        Analysis.ApplyPeriodCommand.Execute();
        Assert.Equal(new UtcTickRange(SampleT.At("10:02:00") - 1, SampleT.At("10:02:00")), Period);
        Assert.Equal((false, (1, 1)), (Analysis.IsEditingPeriod, Analysis.SelectedBuckets!.Value));
        Assert.Contains("10:01:59.9999999 ≤ UTC <", Analysis.PeriodText);
        Assert.Contains("時段未對齊桶邊界", Analysis.PeriodNote);

        Analysis.EditPeriodCommand.Execute();
        Assert.Equal("2026-08-01 10:01:59.9999999", Analysis.StartText);
        Analysis.CancelEditPeriodCommand.Execute();
        Assert.True(Analysis.HasPeriod);

        // 最大合法時間的最後一個 tick 也能來回。
        Analysis.EditPeriodCommand.Execute();
        (Analysis.StartText, Analysis.EndText) = ("9999-12-31 23:59:59.9999999", "9999-12-31 24:00:00");
        Analysis.ApplyPeriodCommand.Execute();
        Assert.Equal(new UtcTickRange(UtcTickRange.MaxEnd - 1, UtcTickRange.MaxEnd), Period);
        Assert.EndsWith("這個時段不在圖表範圍內。", Analysis.PeriodNote);
        Analysis.EditPeriodCommand.Execute();
        Assert.Equal("9999-12-31 24:00:00", Analysis.EndText);
    }

    [Fact]
    public void C2_time_zone_changes_labels_only()
    {
        Open();
        Reply();
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        Reply();
        var (rows, period, queries) = (Analysis.Rows, Period, _queries.Summaries.Count);
        Assert.Equal("2026-08-01 18:01:00 至 18:02:00 UTC+08:00", rows[1].Time);
        Assert.Equal(["18:00", "18:01", "18:02", "18:03"], Analysis.AxisLabels);

        Explorer.TimeZone.SelectedIndex = 1;
        Assert.Equal("2026-08-01 10:01:00 至 10:02:00 UTC+00:00", rows[1].Time);
        Assert.Equal(["10:00", "10:01", "10:02", "10:03"], Analysis.AxisLabels);
        Assert.Same(rows, Analysis.Rows);
        Assert.Equal((period, queries, "", 1), (Period, _queries.Summaries.Count, Analysis.PeriodNote, _queries.Trends.Count));
    }

    [Fact]
    public void C2_repeated_daylight_saving_hours_are_distinguishable()
    {
        // 測試時區在 2026-11-01 02:00 由 UTC-4 回到 UTC-5，01:00 至 02:00 出現兩次。
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2026, 1, 1), new(2026, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 3, 8),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 11, 1));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(-5), "Test", "Test", "Test DST", [rule]);
        Open(zone: zone);
        var start = new DateTime(2026, 11, 1, 4, 0, 0).Ticks;
        _queries.Trends[^1].Result.SetResult(TrendOf([start, start + 9 * TimeSpan.TicksPerHour]));

        var rows = Analysis.Rows.Where(r => r.Time.StartsWith("2026-11-01 01:30:00", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            ["2026-11-01 01:30:00 至 01:35:00 UTC-04:00", "2026-11-01 01:30:00 至 01:35:00 UTC-05:00"], rows.Select(r => r.Time));
        Assert.Contains(Analysis.Rows, r => r.Time == "2026-11-01 01:55:00 UTC-04:00 至 01:00:00 UTC-05:00");
        Assert.Equal(("01:30 -04:00", "01:30 -05:00"), (Analysis.AxisLabels[rows[0].Index], Analysis.AxisLabels[rows[1].Index]));
        Assert.Equal(TimeSpan.TicksPerHour, rows[1].Range.Start - rows[0].Range.Start);

        Analysis.MoveTo(rows[1].Index, extend: false);
        Analysis.CommitSelection();
        Assert.Equal(rows[1].Range, Period);
    }

    [Fact]
    public void C3_late_success_and_failure_never_replace_the_latest_version()
    {
        Open();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Analysis.EditPeriodCommand.Execute();
        (Analysis.StartText, Analysis.EndText) = ("2026-08-01 10:01:00", "2026-08-01 10:02:00");
        Analysis.ApplyPeriodCommand.Execute();
        Assert.Equal((2, 3), (_queries.Trends.Count, _queries.Summaries.Count));
        Assert.True(_queries.Trends[0].Token.IsCancellationRequested && _queries.Summaries[0].Token.IsCancellationRequested
            && _queries.Summaries[1].Token.IsCancellationRequested);

        // 舊查詢先到，不可結束載入，也不可顯示。
        _queries.Trends[0].Result.SetResult(TrendOf([0]));
        _queries.Summaries[0].Result.SetResult(Totals(100, 100));
        _queries.Summaries[1].Result.SetException(new InvalidOperationException("D:\\secret"));
        Assert.Equal((PanelState.Loading, PanelState.Loading), (Analysis.Trend.State, Analysis.Summary.State));
        Assert.Empty(Analysis.SummaryItems);

        _queries.Trends[1].Result.SetResult(Minutes());
        _queries.Summaries[2].Result.SetResult(Totals(4, 4));
        Assert.Equal(("4", 4, false), (Analysis.SummaryItems[0].Value, Analysis.Rows.Count, Analysis.IsLoading));
        Assert.Equal([1, 2], _queries.Summaries[2].Criteria.Baseline.Background.Sources.Ids!);
    }

    [Fact]
    public void C3_late_replies_after_the_latest_are_ignored()
    {
        Open();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Reply();
        var (rows, items) = (Analysis.Rows, Analysis.SummaryItems);
        _queries.Trends[0].Result.SetException(new InvalidOperationException());
        _queries.Summaries[0].Result.SetResult(Totals(100, 100));
        Assert.Same(rows, Analysis.Rows);
        Assert.Same(items, Analysis.SummaryItems);
        Assert.False(Analysis.CanRetry);
    }

    [Fact]
    public void C3_changing_conditions_clears_both_panels_at_once()
    {
        Open();
        Reply();
        Analysis.OnlyServerErrorsCommand.Execute();
        Assert.Equal((0, 0, true, true), (Analysis.Rows.Count, Analysis.SummaryItems.Count, Analysis.Trend.IsLoading, Analysis.Summary.IsLoading));
        _queries.Summaries[^1].Result.SetResult(Totals(8, 3));
        Assert.Equal((0, "3", "基準 8 筆"), (Analysis.Rows.Count, Analysis.SummaryItems[0].Value, Analysis.SummaryItems[0].Detail));
        Assert.Equal("正在查詢趨勢圖…", Analysis.Trend.Message);
    }

    [Fact]
    public void C3_cancel_and_retry_use_the_current_conditions()
    {
        Open();
        Analysis.UriText = "/pay";
        Analysis.ApplyCommand.Execute();
        _queries.Summaries[^1].Result.SetResult(Totals());
        Analysis.CancelQueryCommand.Execute();
        Assert.True(_queries.Trends[^1].Token.IsCancellationRequested);
        Assert.Equal((PanelState.Canceled, PanelState.Ready, true), (Analysis.Trend.State, Analysis.Summary.State, Analysis.CanRetry));
        _queries.Trends[^1].Result.SetResult(Minutes());
        Assert.Empty(Analysis.Rows);

        // 只重試未完成的區塊。
        var summaries = _queries.Summaries.Count;
        Analysis.RetryCommand.Execute();
        _queries.Trends[^1].Result.SetException(new InvalidOperationException("SELECT secret"));
        Assert.Equal("無法取得趨勢圖，請重試。", Analysis.Trend.Message);
        Analysis.RetryCommand.Execute();
        Assert.Equal(UriFilter.Exactly("/pay"), _queries.Trends[^1].Query.Background.Uri);
        _queries.Trends[^1].Result.SetResult(Minutes());
        Assert.Equal((4, false, summaries), (Analysis.Rows.Count, Analysis.CanRetry, _queries.Summaries.Count));
    }

    [Fact]
    public void C3_empty_selection_hides_old_results_and_keeps_the_period()
    {
        Open();
        Reply();
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        var queries = _queries.Summaries.Count;
        Explorer.Selection.Root.ToggleCommand.Execute();
        Assert.Equal((true, false, 0, 0, false), (Analysis.IsSelectionEmpty, Analysis.HasSelection, Analysis.Rows.Count, Analysis.SummaryItems.Count, Analysis.IsLoading));
        _queries.Summaries[^1].Result.SetResult(Totals());
        Assert.Empty(Analysis.SummaryItems);
        Assert.Equal(queries, _queries.Summaries.Count);

        Explorer.Selection.ClearFilterCommand.Execute();
        Assert.Equal((SecondMinute, true), (Period, Analysis.IsLoading));
    }

    [Fact]
    public void C3_all_missing_time_disables_selection_but_the_period_can_be_cleared()
    {
        Open();
        Analysis.EditPeriodCommand.Execute();
        (Analysis.StartText, Analysis.EndText) = ("2026-08-01 10:01", "2026-08-01 10:02");
        Analysis.ApplyPeriodCommand.Execute();
        _queries.Trends[^1].Result.SetResult(TrendOf([], missing: 3));
        _queries.Summaries[^1].Result.SetResult(Totals(0, 0));
        Assert.Equal((true, false, false, true), (Analysis.HasNoTimes, Analysis.HasChart,
            Analysis.EditPeriodCommand.CanExecute(), Analysis.ClearPeriodCommand.CanExecute()));
        Assert.Contains("3 筆請求都沒有時間", Analysis.TrendNote);
        Analysis.MoveTo(0, extend: true);
        Analysis.CommitSelection();
        Assert.Equal((-1, null), (Analysis.CurrentIndex, Analysis.PreviewBuckets));
        Assert.Contains("清除時段", Analysis.SummaryNote);

        Analysis.ClearPeriodCommand.Execute();
        _queries.Summaries[^1].Result.SetResult(Totals(3, 3));
        Assert.Equal(("3", null), (Analysis.SummaryItems[0].Value, Period));
    }

    [Fact]
    public void C3_no_matches_keeps_the_baseline_for_comparison()
    {
        Open();
        Analysis.StatusIndex = 3;
        Analysis.ApplyCommand.Execute();
        _queries.Summaries[^1].Result.SetResult(Totals(8, 0));
        Assert.Equal(["0", "42.86%", "1", "—", "—", "—"], Analysis.SummaryItems.Select(i => i.Value));
        Assert.Contains("移除狀態條件", Analysis.SummaryNote);

        Analysis.RemoveStatusCommand.Execute();
        Analysis.UriText = "/none";
        Analysis.ApplyCommand.Execute();
        _queries.Summaries[^1].Result.SetResult(Totals(0, 0));
        _queries.Trends[^1].Result.SetResult(TrendOf([]));
        Assert.Contains("移除 URL 條件", Analysis.SummaryNote);
        Assert.Equal(("沒有可繪製的請求。", "—"), (Analysis.TrendNote, Analysis.SummaryItems[1].Value));
    }

    [Fact]
    public void Clearing_the_period_or_all_conditions_keeps_the_rest()
    {
        Open();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Explorer.TimeZone.SelectedIndex = 1;
        Analysis.UriText = "/pay";
        Analysis.StatusIndex = 5;
        Analysis.ApplyCommand.Execute();
        Reply();
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();

        Analysis.ClearPeriodCommand.Execute();
        Assert.Equal((null, UriFilter.Exactly("/pay"), StatusFilter.Class(5)), (Period, Last().Item1, Last().Item2));

        Analysis.ClearConditionsCommand.Execute();
        Assert.Equal((UriFilter.Any, StatusFilter.Any), Last());
        Assert.Equal((false, "", 0), (Analysis.HasConditions, Analysis.UriText, Analysis.StatusIndex));
        Assert.Equal([1, 2], _queries.Trends[^1].Query.Background.Sources.Ids!);
        Assert.Equal(1, Explorer.TimeZone.SelectedIndex);
        Assert.False(Analysis.ClearConditionsCommand.CanExecute());
    }

    [Fact]
    public void New_import_replaces_the_analysis_only_when_it_succeeds()
    {
        Open();
        Reply();
        Analysis.OnlyServerErrorsCommand.Execute();
        Reply();
        var old = Analysis;
        foreach (var outcome in new ImportOutcome[] { new ImportOutcome.Canceled(), new ImportOutcome.Failed(ImportFailureReason.DiskFull, null) })
        {
            StartImport();
            _importer.Finish(outcome);
            Assert.Same(old, Analysis);
            Assert.Equal((true, 4), (old.HasStatus, old.Rows.Count));
        }

        Analysis.RemoveStatusCommand.Execute();
        Explorer.TimeZone.SelectedIndex = 1;
        var next = new SessionId(Guid.NewGuid());
        Import(next);
        Assert.NotSame(old, Analysis);
        Assert.True(_queries.Trends[^1].Token.IsCancellationRequested);
        _queries.Trends[^1].Result.SetResult(Minutes());
        Assert.Empty(old.Rows);
        Assert.Equal((ExplorerTab.Requests, false, 1), (Explorer.Tab, Analysis.HasConditions, Explorer.TimeZone.SelectedIndex));
        Explorer.Tab = ExplorerTab.Analysis;
        Assert.Equal(next, _queries.Trends[^1].Query.Background.Session);
    }

    [Fact]
    public void Missing_values_and_real_zeros_differ()
    {
        Open();
        var range = BucketLayout.Create(0, 3 * TimeSpan.TicksPerMinute)!;
        _queries.Trends[^1].Result.SetResult(new(range,
        [
            new(range[0], new(2, new(0, 2)), new(2, new(0, 1), new(0, 1), ByteTotal.None)),
            new(range[1], new(2, new(0, 0)), new(2, P95Latency.None, ByteTotal.None, new(0, 2))),
            new(range[2], new(0, default), MatchMetrics.None),
            new(range[3], new(3, new(1, 3)), new(1, new(1234, 1), new((Int128)long.MaxValue * 2, 1), new(5, 1))),
        ], 0));

        double?[] Values(TrendMetric metric) => [.. Analysis.Rows.Select(r => r.Value(metric))];
        Assert.Equal([2, 2, 0, 1], Values(TrendMetric.Requests));
        Assert.Equal([0, null, null, 100d / 3], Values(TrendMetric.ErrorRate));
        Assert.Equal([0, null, null, 1234], Values(TrendMetric.Latency));
        Assert.Equal([0, null, null, 2d * long.MaxValue], Values(TrendMetric.Sent));
        Assert.Equal([null, 0, null, 5], Values(TrendMetric.Received));
        Assert.Equal(["0.00%（0 / 2）", "—（0 / 0）", "—（0 / 0）", "33.33%（1 / 3）"], Analysis.Rows.Select(r => r.ErrorRate));
        Assert.Equal(["0 ms（1）", "—（0）", "—（0）", "1,234 ms（1）"], Analysis.Rows.Select(r => r.Latency));
        Assert.Equal(["0 B（1）", "—（0）", "—（0）", "18,446,744,073,709,551,614 B（1）"], Analysis.Rows.Select(r => r.Sent));

        // 切換指標不重查，讀值與表格的數字相同。
        Analysis.MoveTo(3, extend: false);
        var readouts = new List<string>();
        for (var i = 0; i < Analysis.MetricOptions.Count; i++)
        {
            Analysis.MetricIndex = i;
            readouts.Add(Analysis.Readout.Split('　')[1]);
        }

        Assert.Equal(
            ["符合 1 筆 / 背景 3 筆", "5xx 比例 33.33%，5xx 1 筆 / 有狀態 3 筆，缺狀態 0 筆", "P95 1,234 ms，1 筆樣本",
                "送出 18,446,744,073,709,551,614 B，1 筆樣本", "收到 5 B，1 筆樣本"], readouts);
        Assert.Single(_queries.Trends);
        Analysis.HoverIndex = 0;
        Assert.Contains("收到 —，0 筆樣本", Analysis.Readout);
    }

    [Theory]
    [InlineData(TrendMetric.Requests, 0, "筆", "0,1", 1)]
    [InlineData(TrendMetric.Requests, 4, "筆", "0,1,2,3,4", 4)]
    [InlineData(TrendMetric.Requests, 13, "筆", "0,5,10,15", 15)]
    [InlineData(TrendMetric.Requests, 4001, "筆", "0,2000,4000,6000", 6000)]
    [InlineData(TrendMetric.ErrorRate, 3, "%", "0,25,50,75,100", 100)]
    [InlineData(TrendMetric.Latency, 900, "ms", "0,500,1000", 1000)]
    [InlineData(TrendMetric.Sent, 700, "B", "0,200,400,600,800", 800)]
    [InlineData(TrendMetric.Received, 20480, "KiB", "0,5,10,15,20", 20480)]
    public void Axis_starts_at_zero_with_round_ticks(TrendMetric metric, double largest, string unit, string labels, double maximum)
    {
        var scale = AxisScale.Create(metric, largest);
        Assert.Equal((unit, labels, maximum), (scale.Unit, string.Join(",", scale.Ticks.Select(t => t.Label.Replace(",", ""))), scale.Maximum));
        Assert.Equal((0, 1), (scale.Ticks[0].Position, scale.Ticks[^1].Position));
    }

    [Fact]
    public void Axis_accepts_the_largest_possible_total()
    {
        var largest = (double)long.MaxValue * long.MaxValue;
        var scale = AxisScale.Create(TrendMetric.Sent, largest);
        Assert.True(scale.Maximum >= largest * 0.999 && scale.Ticks.Count <= 6);
    }

    private UtcTickRange? Period => _queries.Summaries[^1].Criteria.Baseline.Period;

    /// <summary>最後一次查詢的 URL 與狀態。圖與摘要必須使用相同條件。</summary>
    private (UriFilter, StatusFilter) Last()
    {
        var (trend, summary) = (_queries.Trends[^1].Query, _queries.Summaries[^1].Criteria);
        Assert.Equal((trend.Background.Uri, trend.Status), (summary.Baseline.Background.Uri, summary.Status));
        return (trend.Background.Uri, trend.Status);
    }

    /// <summary>每次查詢都停住，由測試決定完成順序。刻意不理會取消權杖，模擬晚到的回應。</summary>
    private sealed class ManualAnalysis : IAnalysisQueryService
    {
        public List<(AnalysisCriteria Criteria, TaskCompletionSource<AnalysisSummary> Result, CancellationToken Token)> Summaries { get; } = [];

        public List<(TrendQuery Query, TaskCompletionSource<Trend> Result, CancellationToken Token)> Trends { get; } = [];

        public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken)
        {
            Summaries.Add((criteria, new(), cancellationToken));
            return Summaries[^1].Result.Task;
        }

        public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken)
        {
            Trends.Add((query, new(), cancellationToken));
            return Trends[^1].Result.Task;
        }

        /// <summary>分組預設立即回覆空頁。設為 <see langword="true"/> 後由測試決定完成順序。</summary>
        public bool HoldGroups { get; set; }

        public List<(GroupQuery Query, TaskCompletionSource<Page<GroupRow>> Result, CancellationToken Token)> Groups { get; } = [];

        public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken)
        {
            Groups.Add((query, new(), cancellationToken));
            if (!HoldGroups)
            {
                Groups[^1].Result.SetResult(new([], 1, 0));
            }

            return Groups[^1].Result.Task;
        }

        public List<(MatchQuery Query, TaskCompletionSource<Page<RequestSummary>> Result, CancellationToken Token)> Matches { get; } = [];

        public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken)
        {
            Matches.Add((query, new(), cancellationToken));
            return Matches[^1].Result.Task;
        }
    }
}
