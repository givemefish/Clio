using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Application;
using Clio.Application.Tests;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

/// <summary>003C：樣本 T 由實際檔案匯入後，以滑鼠與鍵盤操作分析頁。</summary>
public sealed partial class RealImportTests
{
    private static readonly UtcTickRange SecondMinute = new(SampleT.At("10:01:00"), SampleT.At("10:02:00"));

    private async Task<(TestWindow, AnalysisViewModel)> OpenT(
        double width, double height, Func<IAnalysisQueryService, IAnalysisQueryService>? analysis = null)
    {
        var ui = Open(width, height, analysis);
        ui.Picker.Next = SampleT.Write(Logs);
        ui.Shell.OpenFilesCommand.Execute();
        await Ready(ui);
        foreach (var (row, file) in ui.Shell.Preparation!.Rows.Zip(SampleT.Files))
        {
            (row.Environment, row.Host, row.Site) = (file.Attribution.Environment!, file.Attribution.Host!, file.Attribution.Site!);
        }

        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults && !ui.Shell.Explorer!.IsLoading);
        return (ui, ui.Shell.Explorer!.Analysis!);
    }

    private static Task Analyzed(AnalysisViewModel analysis) => Until(() => analysis is { Trend.IsReady: true, Summary.IsReady: true });

    private static string Values(AnalysisViewModel analysis) => string.Join("｜", analysis.SummaryItems.Select(i => i.Value));

    private static async Task ShowChart(TestWindow ui)
    {
        ui.Find<TrendChart>("Chart").BringIntoView();
        await TestWindow.Idle();
    }

    private static Point At(TestWindow ui, int bucket, double x = 0.5)
    {
        var area = ui.Find<TrendChart>("Chart").BucketArea(bucket);
        return new(area.Left + area.Width * x, area.Top + area.Height / 2);
    }

    /// <summary>每個看得見的控制項都在頁面寬度內，不會被裁切。</summary>
    private static void AssertFits(TestWindow ui)
    {
        var scroll = ui.Find<ScrollViewer>("Scroll");
        foreach (var name in new[]
        {
            "UriBox", "StatusBox", "ApplyButton", "ClearConditionsButton", "PeriodText", "EditPeriodButton", "ClearPeriodButton", "StartBox", "EndBox",
            "ApplyPeriodButton", "SummaryList", "MetricBox", "TrendText", "TableButton", "Chart", "ReadoutText", "ApplyBucketsButton", "BucketTable",
            "ByUriButton", "BySiteButton", "SortBox", "ApplyGroupButton", "BackStepButton", "GroupList", "NextGroupsButton", "GroupRangeText", "GroupNameBox",
        })
        {
            var element = ui.Find<FrameworkElement>(name);
            if (element.IsVisible)
            {
                var bounds = element.TransformToAncestor(scroll).TransformBounds(new Rect(element.RenderSize));
                Assert.True(bounds.Left >= 0 && bounds.Right <= scroll.ViewportWidth + 0.5, $"{name}: {bounds}, {scroll.ViewportWidth}");
            }
        }
    }

    /// <summary>整個元件都在捲動範圍的可見部分。</summary>
    private static void AssertInView(TestWindow ui, string name)
    {
        var (scroll, element) = (ui.Find<ScrollViewer>("Scroll"), ui.Find<FrameworkElement>(name));
        var bounds = element.TransformToAncestor(scroll).TransformBounds(new Rect(element.RenderSize));
        Assert.True(element.IsVisible && bounds.Top >= -0.5 && bounds.Bottom <= scroll.ViewportHeight + 0.5, $"{name}: {bounds}, {scroll.ViewportHeight}");
    }

    [Fact]
    public Task T_C1_a_whole_day_is_drawn_as_288_buckets() => UiThread.Run(async () =>
    {
        // 每五分鐘一桶。每 48 桶缺 6 桶，另有一段沒有耗時。
        var start = new DateTime(2026, 8, 1);
        var path = Write("day.log", ["#Fields: date time cs-uri-stem sc-status time-taken sc-bytes", .. Enumerable.Range(0, 288)
            .Where(i => i % 48 < 42 || i == 287)
            .SelectMany(i => Enumerable.Range(0, 1 + i % 7).Select(n =>
                $"{start.AddMinutes(5 * i):yyyy-MM-dd HH:mm:ss} /p {(n % 5 == 4 ? 500 : 200)} {(i is > 100 and < 120 ? "-" : 50 + i % 90)} 1024"))]);
        var ui = Open();
        ui.Picker.Next = [path];
        ui.Shell.OpenFilesCommand.Execute();
        await Ready(ui);
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults);
        ui.Shell.Explorer!.Tab = ExplorerTab.Analysis;
        var analysis = ui.Shell.Explorer.Analysis!;
        await Analyzed(analysis);
        Assert.Equal(288, analysis.Rows.Count);
        Assert.StartsWith("每桶 5 分鐘", analysis.TrendText);
        ui.Capture("003c-17-dense-requests-1360x820");
        analysis.MetricIndex = 2;
        await ShowChart(ui);
        ui.Capture("003c-18-dense-latency-1360x820");
        await ui.Drag(ui.Find<TrendChart>("Chart"), At(ui, 200), At(ui, 150));
        await Analyzed(analysis);
        Assert.Equal((150, 200), analysis.SelectedBuckets);

        // 表格只建立看得見的列。
        analysis.IsTableOpen = true;
        await TestWindow.Idle();
        var table = ui.Find<ListView>("BucketTable");
        Assert.InRange(Enumerable.Range(0, 288).Count(i => table.ItemContainerGenerator.ContainerFromIndex(i) is not null), 1, 60);
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task T_C1_C4_summary_metrics_and_table_match(int width, int height) => UiThread.Run(async () =>
    {
        var (ui, analysis) = await OpenT(width, height);
        Assert.Equal("只依來源，不套用分析條件", ui.Find<TextBlock>("ListScopeText").Text);
        ui.Capture($"003c-01-requests-{width}x{height}");
        Assert.Equal(PanelState.Idle, analysis.Trend.State);

        await ui.Click(ui.Find<TabItem>("AnalysisTab"));
        await Analyzed(analysis);
        Assert.Equal("8｜42.86%｜1｜900 ms｜1,900 B｜190 B", Values(analysis));
        Assert.Equal("每桶 1 分鐘　背景 8 筆，缺時 1 筆未入圖", ui.Find<TextBlock>("TrendText").Text);
        Assert.Equal(["1", "4", "1", "1"], analysis.Rows.Select(r => r.Requests));
        Assert.False(ui.Find<TextBlock>("RangeText").IsVisible);
        AssertFits(ui);
        ui.Capture($"003c-02-analysis-{width}x{height}");

        analysis.IsTableOpen = true;
        await ShowChart(ui);
        for (var i = 0; i < analysis.MetricOptions.Count; i++)
        {
            analysis.MetricIndex = i;
            analysis.MoveTo(1, extend: false);
            await TestWindow.Idle();
            AssertFits(ui);
            ui.Capture($"003c-03-metric-{i}-{width}x{height}");
        }

        ui.Find<ListView>("BucketTable").BringIntoView();
        await TestWindow.Idle();
        ui.Capture($"003c-04-table-{width}x{height}");
        ui.Capture($"003c-04-table-{width}x{height}-125pct", 1.25);
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task T_C2_mouse_selects_reverses_and_cancels(int width, int height) => UiThread.Run(async () =>
    {
        var (ui, analysis) = await OpenT(width, height);
        await ui.Click(ui.Find<TabItem>("AnalysisTab"));
        await Analyzed(analysis);
        await ShowChart(ui);
        var chart = ui.Find<TrendChart>("Chart");

        // 單桶。
        await ui.Drag(chart, At(ui, 1, 0.2), At(ui, 1, 0.8));
        await Analyzed(analysis);
        Assert.Equal(("4｜66.67%｜1｜900 ms｜700 B｜70 B", "2026-08-01 10:01:00 ≤ UTC < 2026-08-01 10:02:00"),
            (Values(analysis), ui.Find<TextBlock>("PeriodText").Text));
        ui.Capture($"003c-05-second-minute-{width}x{height}");

        // 拖曳中只預覽，Esc 之後放開也不套用。
        await ShowChart(ui);
        await ui.Drag(chart, At(ui, 3), At(ui, 2), async () =>
        {
            Assert.Equal(((2, 3), (1, 1)), (analysis.PreviewBuckets!.Value, analysis.SelectedBuckets!.Value));
            ui.Capture($"003c-06-preview-{width}x{height}");
            await ui.Press(Key.Escape);
            Assert.Null(analysis.PreviewBuckets);
        });
        Assert.Equal((1, 1), analysis.SelectedBuckets);

        // 反向拖曳，拖出圖外時停在邊界。
        await ui.Drag(chart, At(ui, 2), At(ui, 0, -0.5));
        await Analyzed(analysis);
        Assert.Equal(((0, 2), "6"), (analysis.SelectedBuckets!.Value, analysis.SummaryItems[0].Value));

        // 游標與焦點的讀值相同。
        await ShowChart(ui);
        await ui.Drag(chart, At(ui, 1), At(ui, 1));
        await Analyzed(analysis);
        var focused = analysis.Readout;
        analysis.MoveTo(0, extend: false);
        var point = chart.PointToScreen(At(ui, 1, 0.6));
        Native.Move((int)point.X, (int)point.Y);
        await Until(() => analysis.HoverIndex == 1);
        Assert.Equal(focused, ui.Find<TextBlock>("ReadoutText").Text);

        ui.Find<Button>("ClearPeriodButton").BringIntoView();
        await TestWindow.Idle();
        await ui.Click(ui.Find<Button>("ClearPeriodButton"));
        await Analyzed(analysis);
        Assert.Equal((false, "8", "EditPeriodButton"), (analysis.HasPeriod, analysis.SummaryItems[0].Value, TestWindow.Focused));
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task T_C2_C4_everything_is_reachable_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var (ui, analysis) = await OpenT(width, height);
        ((TabItem)ui.Find<TabControl>("Tabs").Items[0]).Focus();
        await ui.Press(Key.Right);
        await ui.Press(Key.Right);
        await Analyzed(analysis);
        Assert.Equal("SelectedTab", TestWindow.Focused);

        // 圖：右鍵兩次到第二桶，Enter 套用。
        await ui.Move(Key.Tab, "Chart");
        await ui.Press(Key.Right);
        await ui.Press(Key.Right);
        Assert.Contains("符合 4 筆", ui.Find<TextBlock>("ReadoutText").Text);
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal("4｜66.67%｜1｜900 ms｜700 B｜70 B", Values(analysis));
        Assert.Equal("Chart", TestWindow.Focused);
        AssertInView(ui, "Chart");
        ui.Capture($"003c-06-keyboard-chart-{width}x{height}");
        await ui.Press(Key.LeftShift, Key.Right);
        Assert.Equal((1, 2), analysis.PreviewBuckets);
        await ui.Press(Key.Escape);
        Assert.Equal((null, (1, 1)), (analysis.PreviewBuckets, analysis.SelectedBuckets!.Value));

        // 清除時段。
        ui.Find<Button>("EditPeriodButton").Focus();
        await ui.Press(Key.Tab);
        Assert.Equal("ClearPeriodButton", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal((false, "EditPeriodButton"), (analysis.HasPeriod, TestWindow.Focused));

        // 桶資料表。
        await ui.Move(Key.Tab, "TableButton");
        await ui.Press(Key.Space);
        Assert.True(analysis.IsTableOpen);
        await ui.Move(Key.Tab, "Bucket:0");
        await ui.Press(Key.Down);
        Assert.Equal("Bucket:1", TestWindow.Focused);
        await ui.Press(Key.LeftShift, Key.Down);
        Assert.Equal((1, 2), analysis.PreviewBuckets);
        await ui.Press(Key.LeftShift, Key.Up);
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal(("4", "66.67%", "Bucket:1"), (analysis.SummaryItems[0].Value, analysis.SummaryItems[1].Value, TestWindow.Focused));
        ui.Capture($"003c-07-keyboard-table-{width}x{height}");

        // UTC 輸入：錯誤指向欄位，改正後只含 A4 的一個 tick。
        ui.Find<Button>("EditPeriodButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal("時段起點（UTC，包含）", TestWindow.Focused);
        analysis.StartText = "2026-08-01 10:02:00";
        await ui.Press(Key.Enter);
        Assert.Equal(("時段終點（UTC，不包含）", "終點必須晚於起點。", "4"),
            (TestWindow.Focused, ui.Find<TextBlock>("EndErrorText").Text, analysis.SummaryItems[0].Value));
        AssertFits(ui);
        AssertInView(ui, "EndErrorText");
        ui.Capture($"003c-08-period-error-{width}x{height}");
        analysis.StartText = "2026-08-01 10:01:59.9999999";
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal(("1", "EditPeriodButton"), (analysis.SummaryItems[0].Value, TestWindow.Focused));
        ui.Capture($"003c-09-one-tick-{width}x{height}");

        // URL 與狀態：Enter 套用，標籤與全部清除。
        ui.Find<TextBox>("UriBox").Focus();
        await ui.Press(Key.Oem2);
        await ui.Press(Key.P);
        await ui.Press(Key.A);
        await ui.Press(Key.Y);
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal("URL：/pay", analysis.UriTag);
        await ui.Press(Key.Tab);
        Assert.Equal("StatusBox", TestWindow.Focused);
        for (var i = 0; i < 5; i++)
        {
            await ui.Press(Key.Down);
        }

        await ui.Press(Key.Tab);
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal(("狀態：5xx", "0"), (analysis.StatusTag, analysis.SummaryItems[0].Value));
        AssertFits(ui);
        ui.Capture($"003c-10-conditions-{width}x{height}");
        await ui.Move(Key.Tab, "UriTagButton");
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal((false, true, "URL 條件"), (analysis.HasUri, analysis.HasStatus, TestWindow.Focused));
        await ui.Move(Key.Tab, "ClearConditionsButton");
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal((false, "8", "URL 條件"), (analysis.HasConditions, analysis.SummaryItems[0].Value, TestWindow.Focused));
        await Close(ui);
    });

    [Fact]
    public Task T_C3_loading_cancel_retry_and_empty_states() => UiThread.Run(async () =>
    {
        GatedAnalysis gated = null!;
        var (ui, analysis) = await OpenT(1360, 820, inner => gated = new(inner));
        var first = new TaskCompletionSource();
        gated.Before = () => first.Task;
        await ui.Click(ui.Find<TabItem>("AnalysisTab"));
        Assert.True(analysis.IsLoading);
        ui.Capture("003c-11-loading-1360x820");
        ui.Find<Button>("CancelQueryButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal((PanelState.Canceled, PanelState.Canceled, "RetryQueryButton"), (analysis.Trend.State, analysis.Summary.State, TestWindow.Focused));
        ui.Capture("003c-12-canceled-1360x820");

        gated.Before = () => throw new InvalidOperationException("SELECT secret");
        await ui.Press(Key.Enter);
        await Until(() => analysis.Trend.State == PanelState.Failed && analysis.Summary.State == PanelState.Failed);
        ui.Capture("003c-13-failed-1360x820");

        // 首次查詢仍未回應，改來源與時段後才讓它完成。
        gated.Before = () => first.Task;
        ui.Find<Button>("RetryQueryButton").Focus();
        await ui.Press(Key.Enter);
        gated.Before = null;
        var explorer = ui.Shell.Explorer!;
        explorer.Selection.Root.Children.Single(n => n.Name == "測試").ToggleCommand.Execute();
        await Analyzed(analysis);
        analysis.MoveTo(1, extend: false);
        analysis.CommitSelection();
        await Analyzed(analysis);
        first.SetResult();
        await Task.Delay(300);
        await TestWindow.Idle();
        Assert.Equal(("4｜66.67%｜1｜900 ms｜700 B｜70 B", "每桶 1 分鐘　背景 7 筆", false), (Values(analysis), analysis.TrendText, analysis.IsLoading));

        explorer.Selection.Root.ToggleCommand.Execute();
        explorer.Selection.Root.ToggleCommand.Execute();
        await TestWindow.Idle();
        Assert.Equal((true, false), (ui.Find<TextBlock>("EmptySelectionText").IsVisible, ui.Find<ItemsControl>("SummaryList").IsVisible));
        ui.Capture("003c-14-no-selection-1360x820");

        explorer.Selection.Root.Children.Single(n => n.Name == "測試").ToggleCommand.Execute();
        await Analyzed(analysis);
        Assert.Equal((false, true), (ui.Find<TrendChart>("Chart").IsVisible, ui.Find<TextBlock>("TrendNote").IsVisible));
        Assert.False(ui.Find<Button>("EditPeriodButton").IsEnabled);
        ui.Capture("003c-15-all-missing-time-1360x820");
        ui.Find<Button>("ClearPeriodButton").Focus();
        await ui.Press(Key.Enter);
        await Analyzed(analysis);
        Assert.Equal(("1", "URL 條件"), (analysis.SummaryItems[0].Value, TestWindow.Focused));

        explorer.Selection.ClearFilterCommand.Execute();
        analysis.StatusIndex = 3;
        analysis.ApplyCommand.Execute();
        await Analyzed(analysis);
        Assert.Equal("0｜42.86%｜1｜—｜—｜—", Values(analysis));
        ui.Capture("003c-16-no-matches-1360x820");
        await Close(ui);
    });

    [Fact]
    public Task T_C4_chart_and_summary_are_exposed_to_assistive_technology() => UiThread.Run(async () =>
    {
        var (ui, analysis) = await OpenT(1360, 820);
        ui.Shell.Explorer!.Tab = ExplorerTab.Analysis;
        await Analyzed(analysis);
        analysis.IsTableOpen = true;
        analysis.MoveTo(1, extend: false);
        await TestWindow.Idle();

        var peers = Peers(UIElementAutomationPeer.CreatePeerForElement(ui.Window)).ToList();
        var chart = Assert.Single(peers, p => p.GetAutomationId() == "Chart");
        Assert.Equal(("趨勢圖", analysis.Readout), (chart.GetName(), ((IValueProvider)chart.GetPattern(PatternInterface.Value)).Value));
        Assert.Contains(peers, p => p.GetName() == "5xx 比例 42.86%，3 / 7 筆有狀態");
        Assert.Contains(peers, p => p.GetName() == analysis.Rows[1].AccessibleName);
        Assert.DoesNotContain(peers, p => p.GetName().Contains("Clio.", StringComparison.Ordinal));
        await Close(ui);
    });

    private static IEnumerable<AutomationPeer> Peers(AutomationPeer peer)
    {
        peer.ResetChildrenCache();
        return (peer.GetChildren() ?? []).SelectMany(Peers).Prepend(peer);
    }

    /// <summary>取得資料後延後交給畫面。刻意不理會取消權杖，模擬晚到的回應。</summary>
    private sealed class GatedAnalysis(IAnalysisQueryService inner) : IAnalysisQueryService
    {
        public Func<Task>? Before { get; set; }

        public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken) =>
            ReplyAsync(inner.GetSummaryAsync(criteria, CancellationToken.None));

        public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken) =>
            ReplyAsync(inner.GetTrendAsync(query, CancellationToken.None));

        public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken) => inner.GetGroupsAsync(query, cancellationToken);

        public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken) => inner.GetMatchesAsync(query, cancellationToken);

        private async Task<T> ReplyAsync<T>(Task<T> query)
        {
            var wait = Before;
            var result = await query;
            if (wait is not null)
            {
                await wait();
            }

            return result;
        }
    }
}
