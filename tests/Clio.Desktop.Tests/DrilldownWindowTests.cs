using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Application.Tests;
using Clio.Import.Tests;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

/// <summary>003E：從分析回查請求、看明細再返回。</summary>
public sealed partial class RealImportTests
{
    private static string RequestRows(TestWindow ui) =>
        string.Join(" ", ui.Shell.Explorer!.Requests.Select(r => $"{r.Source}:{r.Line}/{r.Status}/{r.Duration}"));

    /// <summary>取得焦點的列完整可見，條件列與分頁列不超出寬度。</summary>
    private static void AssertRowVisible(TestWindow ui)
    {
        var (scroll, row) = (ui.Find<ScrollViewer>("RequestScroll"), Assert.IsType<ListViewItem>(Keyboard.FocusedElement));
        var bounds = row.TransformToAncestor(scroll).TransformBounds(new Rect(row.RenderSize));
        Assert.True(bounds.Top >= -0.5 && bounds.Bottom <= scroll.ViewportHeight + 0.5, $"{bounds}, {scroll.ViewportHeight}");
        foreach (var name in new[] { "ReturnButton", "UriConditionButton", "StatusConditionButton", "PeriodConditionButton", "ClearConditionsInListButton" })
        {
            var button = ui.Find<Button>(name);
            Assert.True(button.IsVisible);
            var area = button.TransformToAncestor(scroll).TransformBounds(new Rect(button.RenderSize));
            Assert.True(area.Left >= 0 && area.Right <= scroll.ViewportWidth + 0.5, $"{name}: {area}, {scroll.ViewportWidth}");
        }
    }

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task T_E1_E4_import_to_rows_and_back_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var size = $"{width}x{height}";
        var ui = Open(width, height);
        await Pick(ui, [.. SampleT.Write(Logs)]);
        foreach (var (row, file) in ui.Shell.Preparation!.Rows.Zip(SampleT.Files))
        {
            (row.Environment, row.Host, row.Site) = (file.Attribution.Environment!, file.Attribution.Host!, file.Attribution.Site!);
        }

        await ui.Press(Key.Enter);
        await Imported(ui);
        var analysis = ui.Shell.Explorer!.Analysis!;
        await MoveBack(ui, "SelectedTab");
        await ui.Press(Key.Right);
        await ui.Press(Key.Right);
        await Grouped(analysis);

        // 第二分鐘，只看 5xx。
        await ui.Move(Key.Tab, "Chart");
        await ui.Press(Key.Right);
        await ui.Press(Key.Right);
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        await MoveBack(ui, "Button");
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("狀態：5xx", "2"), (analysis.StatusTag, analysis.SummaryItems[0].Value));

        // 套用 /pay，再依主機比較並停在 WEB02。
        await ui.Move(Key.Tab, "ByUriButton");
        await ui.Press(Key.Space);
        await Grouped(analysis);
        await ui.Move(Key.Tab, "Group:/pay");
        await MoveBack(ui, "ApplyGroupButton");
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        await MoveBack(ui, "ByHostButton");
        await ui.Press(Key.Space);
        await Grouped(analysis);
        await ui.Move(Key.Tab, "Group:正式 / WEB01");
        await ui.Press(Key.Down);
        await MoveBack(ui, "ViewMatchesButton");
        await Capture(ui, "GroupList", $"003e-01-before-{size}");
        var before = (Ranking(analysis), analysis.PeriodTag, analysis.UriTag, analysis.Groups.SelectedName);

        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal(("A.log:3/503/900 B.log:2/500/300", "RequestList"), (RequestRows(ui), TestWindow.Focused));
        Assert.Equal(("2", "1–2 / 2 筆", "已套用分析條件"),
            (ui.Find<TextBlock>("RequestCountText").Text, ui.Find<TextBlock>("RangeText").Text, ui.Find<TextBlock>("ListScopeText").Text));
        Assert.Equal("請求 2 筆", AutomationProperties.GetName((TabItem)ui.Find<TabControl>("Tabs").Items[0]));
        Assert.Equal(("移除 URL：/pay", "移除 狀態：5xx", "移除 時段：2026-08-01 10:01:00 ≤ UTC < 2026-08-01 10:02:00"),
            (AutomationProperties.GetName(ui.Find<Button>("UriConditionButton")), AutomationProperties.GetName(ui.Find<Button>("StatusConditionButton")),
                AutomationProperties.GetName(ui.Find<Button>("PeriodConditionButton"))));

        await OpenRow(ui, "B.log:2");
        var text = ScreenText(ui.Find<Border>("DetailPanel"));
        foreach (var expected in new[] { "500", "/pay", "B.log", "第 2 行", "WEB02" })
        {
            Assert.Contains(expected, text);
        }

        ui.Capture($"003e-02-detail-{size}");
        await ui.Press(Key.Escape);
        Assert.Equal("B.log:2", TestWindow.Focused);
        AssertRowVisible(ui);
        ui.Capture($"003e-03-matches-{size}");

        // 返回後條件、排名、選取與焦點都和離開前相同。
        await MoveBack(ui, "ReturnButton");
        await ui.Press(Key.Enter);
        await TestWindow.Idle();
        Assert.Equal((before, "ViewMatchesButton"), ((Ranking(analysis), analysis.PeriodTag, analysis.UriTag, analysis.Groups.SelectedName), TestWindow.Focused));
        Assert.Equal("正式 / WEB02", ((GroupRowViewModel)ui.Find<ListView>("GroupList").SelectedItem).Name);
        await Capture(ui, "GroupList", $"003e-04-returned-{size}");

        // 再限 WEB02。
        await MoveBack(ui, "ApplyGroupButton");
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        await ui.Move(Key.Tab, "ViewMatchesButton");
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal(("B.log:2/500/300", "WEB02"), (RequestRows(ui), ui.Shell.Explorer.Selection.Chips.Single().Name));
        ui.Capture($"003e-05-web02-{size}");

        // 解析問題頁只依來源，這裡只有 B。
        await MoveBack(ui, "SelectedTab");
        await ui.Press(Key.Right);
        await Imported(ui);
        Assert.Equal(("0", "1", "只依來源，不套用分析條件", false),
            (ui.Find<TextBlock>("IssueCountText").Text, ui.Find<TextBlock>("RequestCountText").Text, ui.Find<TextBlock>("ListScopeText").Text, ui.Find<Border>("ConditionBar").IsVisible));
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task T_E3_loading_cancel_empty_and_removing_conditions(int width, int height) => UiThread.Run(async () =>
    {
        var size = $"{width}x{height}";
        GatedAnalysis gated = null!;
        var (ui, analysis) = await OpenT(width, height, inner => gated = new(inner));
        var explorer = ui.Shell.Explorer!;
        explorer.Tab = ExplorerTab.Analysis;
        await Grouped(analysis);
        analysis.UriText = "/pay";
        analysis.StatusIndex = 5;
        analysis.ApplyCommand.Execute();
        await Grouped(analysis);

        var late = new TaskCompletionSource();
        gated.BeforeMatches = () => late.Task;
        await TestWindow.Idle();
        ui.Find<Button>("ViewMatchesButton").Focus();
        await ui.Press(Key.Enter);
        Assert.True(explorer.IsLoading);
        ui.Capture($"003e-06-loading-{size}");
        AssertBelowConditions("CancelPageButton");
        ui.Find<Button>("CancelPageButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal(("RetryPageButton", "已取消查詢，這一頁尚未完成。"), (TestWindow.Focused, explorer.LoadFailedText));
        AssertBelowConditions("RetryPageButton");
        ui.Capture($"003e-07-canceled-{size}");
        gated.BeforeMatches = null;
        await ui.Press(Key.Enter);
        await Imported(ui);
        late.SetResult();
        await Task.Delay(200);
        await TestWindow.Idle();
        Assert.Equal(("A.log:3/503/900 B.log:2/500/300 C.log:2/502/800", "RequestList"), (RequestRows(ui), TestWindow.Focused));

        // 逐一移除條件。焦點留在條件列，全部清除後仍可返回。
        ui.Find<Button>("UriConditionButton").Focus();
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal((false, "ClearConditionsInListButton"), (analysis.HasUri, TestWindow.Focused));
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal((8L, "ReturnButton", ""), (explorer.RequestCount, TestWindow.Focused, explorer.ListScopeText));
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("8", "ViewMatchesButton"), (analysis.SummaryItems[0].Value, TestWindow.Focused));

        // 沒有符合的請求。
        analysis.StatusIndex = 3;
        analysis.ApplyCommand.Execute();
        await Grouped(analysis);
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal((true, "沒有符合分析條件的請求。", "0 筆"), (explorer.IsPageEmpty, explorer.EmptyText, explorer.RangeText));
        ui.Capture($"003e-08-no-matches-{size}");

        // 不是由分析頁開啟時，清除後條件列消失，由清單接住焦點。
        explorer.Tab = ExplorerTab.Analysis;
        explorer.Tab = ExplorerTab.Requests;
        await Imported(ui);
        ui.Find<Button>("ClearConditionsInListButton").Focus();
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.Equal((false, "RequestList"), (ui.Find<Border>("ConditionBar").IsVisible, TestWindow.Focused));
        var (scroll, list) = (ui.Find<ScrollViewer>("RequestScroll"), ui.Find<ListView>("RequestList"));
        Assert.Equal(0, scroll.ScrollableHeight);
        Assert.InRange(list.ActualHeight, scroll.ActualHeight - 1, scroll.ActualHeight);
        ui.Capture($"003e-09-plain-list-{size}");
        await Close(ui);

        void AssertBelowConditions(string name)
        {
            var (bar, button) = (ui.Find<Border>("ConditionBar"), ui.Find<Button>(name));
            Assert.True(button.IsVisible);
            var (barBottom, top) = (bar.TranslatePoint(new(0, bar.ActualHeight), ui.Window).Y, button.TranslatePoint(default, ui.Window).Y);
            Assert.True(top >= barBottom - 0.5, $"{name}: {top}, {barBottom}");
        }
    });
}
