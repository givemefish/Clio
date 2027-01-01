using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Demo;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

public partial class MainWindowTests
{
    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task A9_sources_are_confirmed_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(width, height);
        await ui.Open(DemoScenario.MultiHost, folder: true);
        Assert.Equal("StartImportButton", TestWindow.Focused);
        Assert.Equal(7, ui.Find<ItemsControl>("PreparedRows").Items.Count);
        Assert.False(ui.Find<CheckBox>("SaveRulesBox").IsChecked);
        AssertInside(ui, ui.Find<Button>("StartImportButton"));
        AssertInside(ui, ui.Find<Button>("BackButton"));
        ui.Capture($"17-confirm-{width}x{height}");

        ui.Find<CheckBox>("SaveRulesBox").Focus();
        await ui.Press(Key.Tab);
        Assert.StartsWith("環境，", TestWindow.Focused);
        await ui.Press(Key.Tab);
        Assert.StartsWith("主機，", TestWindow.Focused);
        await ui.Press(Key.End);
        await ui.Press(Key.D9);
        var row = ui.Shell.Preparation!.Rows[0];
        Assert.Equal(("WEB019", "手動指定"), (row.Host, row.Evidence));

        ui.Find<CheckBox>("DetectHostsBox").Focus();
        await ui.Press(Key.Space);
        Assert.Equal(("WEB019", ""), (row.Host, ui.Shell.Preparation.Rows[1].Host));
        await ui.Press(Key.Space);
        Assert.Equal("WEB01", ui.Shell.Preparation.Rows[1].Host);

        ui.Find<CheckBox>("SaveRulesBox").Focus();
        await ui.Press(Key.Space);
        Assert.Empty(ui.Find<ItemsControl>("RuleItems").Items);
        ui.Shell.Preparation.Rows[3].Host = "WEB05";
        await TestWindow.Idle();
        Assert.Single(ui.Find<ItemsControl>("RuleItems").Items);
        AssertInside(ui, ui.Find<Button>("StartImportButton"));
        ui.Capture($"18-confirm-rules-{width}x{height}");

        ui.Find<Button>("StartImportButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal(ShellPhase.Results, ui.Shell.Phase);
        Assert.Equal(("18", "4"), Counts(ui));
    });

    [Fact]
    public Task A6_source_panel_opens_by_host_count_and_remembers_a_manual_collapse() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        var panel = ui.Find<Border>("SourcePanel");
        foreach (var scenario in new[] { DemoScenario.SingleFile, DemoScenario.SingleHost })
        {
            await ui.Import(scenario);
            Assert.False(panel.IsVisible);
        }

        await ui.Import(DemoScenario.MultiHost);
        Assert.True(panel.IsVisible);
        Assert.Equal(244, panel.ActualWidth, 1.0);

        ui.Find<Button>("CloseSourceButton").Focus();
        await ui.Press(Key.Enter);
        Assert.False(panel.IsVisible);
        Assert.Equal("SourceButton", TestWindow.Focused);
        ui.Shell.Explorer!.Tab = ExplorerTab.Issues;
        ui.Window.Width = 1024;
        await TestWindow.Idle();
        ui.Window.Width = 1360;
        await TestWindow.Idle();
        Assert.False(panel.IsVisible);
        Assert.Equal(("18", "4"), Counts(ui));
    });

    [Fact]
    public Task A7_tree_works_from_the_keyboard() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.MultiHost);
        ui.Find<Button>("SourceButton").Focus();
        await ui.Press(Key.Tab);
        Assert.Equal("Tree:全部來源", TestWindow.Focused);
        await ui.Press(Key.Space);
        Assert.Equal(("0", "0"), Counts(ui));

        await ui.Press(Key.Down);
        Assert.Equal("Tree:Production", TestWindow.Focused);
        Assert.Equal(("0", "0"), Counts(ui));
        await ui.Press(Key.Space);
        Assert.Equal(("15", "3"), Counts(ui));
        Assert.Null(ui.Shell.Explorer!.Selection.Root.IsChecked);

        // 左右鍵只收合與展開。
        await ui.Press(Key.Left);
        Assert.False(ui.Shell.Explorer.Selection.Root.Children[0].IsExpanded);
        await ui.Press(Key.Right);
        Assert.True(ui.Shell.Explorer.Selection.Root.Children[0].IsExpanded);
        Assert.Equal(("15", "3"), Counts(ui));

        await ui.Press(Key.Space);
        await ui.Move(Key.Down, "Tree:W3SVC1");
        await ui.Press(Key.Space);
        Assert.Equal(("6", "1"), Counts(ui));
        await ui.Press(Key.Right);
        await ui.Press(Key.Down);
        Assert.Equal("Tree:u_ex260801.log", TestWindow.Focused);
        await ui.Press(Key.Space);
        Assert.Equal(("2", "0"), Counts(ui));
        ui.Capture("19-tree-partial-1360x820");

        // Tab 離開樹狀清單，Shift+Tab 回到同一個節點。
        await ui.Press(Key.Tab);
        Assert.Equal("CloseSourceButton", TestWindow.Focused);
        await ui.Press(Key.LeftShift, Key.Tab);
        Assert.Equal("Tree:u_ex260801.log", TestWindow.Focused);
        await ui.Press(Key.LeftShift, Key.Tab);
        Assert.Equal("SourceButton", TestWindow.Focused);
    });

    [Fact]
    public Task A8_A10_cross_host_view() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1440, 820);
        await ui.Import(DemoScenario.MultiHost);
        var explorer = ui.Shell.Explorer!;
        explorer.Selection.Root.ToggleCommand.Execute();
        var production = explorer.Selection.Root.Children[0];
        production.Children.Single(h => h.Name == "WEB01").ToggleCommand.Execute();
        production.Children.Single(h => h.Name == "WEB03").ToggleCommand.Execute();
        await TestWindow.Idle();
        Assert.Equal(("12", "2"), Counts(ui));
        Assert.Equal(2, ui.Find<ItemsControl>("Chips").Items.Count);
        Assert.Equal("已選 2 / 4 台主機　3 個站台　4 / 7 個檔案", ui.Find<TextBlock>("SelectionSummary").Text);

        explorer.SelectedRequest = explorer.Requests.Single(r => r.Status == "500");
        explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();
        AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
        AssertInside(ui, ui.Find<Button>("ClearFilterButton"));
        Assert.Equal(0, FindScroll(ui.Find<ListView>("RequestList"))!.ScrollableWidth);
        ui.Capture("20-cross-host-1440x820");
        ui.Capture("20-cross-host-1440x820-125pct", 1.25);

        // 頁籤之後依序是標籤、清除篩選與清單。
        ui.Find<Button>("CloseSourceButton").Focus();
        await ui.Press(Key.Tab);
        Assert.Equal("SelectedTab", TestWindow.Focused);
        await ui.Press(Key.Tab);
        await ui.Press(Key.Enter);
        Assert.Equal(("4", "1"), Counts(ui));
        Assert.Equal("ClearFilterButton", TestWindow.Focused);
        Assert.False(ui.Find<Border>("DetailPanel").IsVisible);

        explorer.Selection.Chips[0].RemoveCommand.Execute();
        await TestWindow.Idle();
        Assert.Equal(("0", "0"), Counts(ui));
        Assert.Equal("未選取來源", ui.Find<TextBlock>("ScopeText").Text);
        ui.Capture("21-no-selection-1440x820");

        ui.Find<Button>("ClearFilterButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal(("18", "4"), Counts(ui));
        Assert.Equal("SourceButton", TestWindow.Focused);
    });

    [Theory]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task A6_narrow_source_covers_the_list_and_returns_to_the_same_row(int width, int height) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(width, height);
        await ui.Import(DemoScenario.MultiHost);
        Assert.False(ui.Find<Border>("SourcePanel").IsVisible);
        ui.Capture($"22-narrow-list-{width}x{height}");
        var list = ui.Find<ListView>("RequestList");
        list.SelectedIndex = 15;
        list.ScrollIntoView(list.SelectedItem);
        list.UpdateLayout();
        var offset = FindScroll(list)!.VerticalOffset;

        ui.Find<Button>("SourceButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal("Tree:全部來源", TestWindow.Focused);
        Assert.False(ui.Find<Border>("ListPanel").IsVisible);
        AssertInside(ui, ui.Find<Button>("CloseSourceButton"));
        ui.Capture($"23-narrow-source-{width}x{height}");

        await ui.Press(Key.Escape);
        Assert.False(ui.Find<Border>("SourcePanel").IsVisible);
        Assert.Equal("u_ex260801.log:5", TestWindow.Focused);
        Assert.Equal(offset, FindScroll(list)!.VerticalOffset);

        await ui.Press(Key.Enter);
        Assert.Equal("CloseDetailButton", TestWindow.Focused);
        AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
        ui.Capture($"24-narrow-detail-{width}x{height}");
        await ui.Press(Key.Escape);
        Assert.Equal("u_ex260801.log:5", TestWindow.Focused);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task R1_widened_detail_stays_usable_beside_the_source_panel(bool sourceOpen) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1600, 820);
        await ui.Import(DemoScenario.MultiHost);
        var explorer = ui.Shell.Explorer!;
        explorer.IsSourcePanelOpen = sourceOpen;
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();
        ui.Find<GridSplitter>("Splitter").Focus();
        for (var i = 0; i < 20; i++)
        {
            await ui.Press(Key.Left);
        }

        foreach (var width in new[] { 1360, 1131 })
        {
            ui.Window.Width = width;
            await TestWindow.Idle();
            Assert.Equal(sourceOpen, ui.Find<Border>("SourcePanel").IsVisible);
            Assert.True(ui.Find<Border>("ListPanel").ActualWidth >= 479);
            AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
            AssertInside(ui, ui.Find<ScrollViewer>("DetailScroll"));
            Assert.Equal(0, ui.Find<ScrollViewer>("DetailScroll").ScrollableWidth);
        }

        ui.Capture($"25-widened-1131-source-{(sourceOpen ? "open" : "closed")}");

        // 展開來源時重新分配寬度，明細仍完整可見。
        explorer.ToggleSourcePanelCommand.Execute();
        await TestWindow.Idle();
        AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
        await ui.Click(ui.Find<Button>("CloseDetailButton"));
        Assert.Null(explorer.Detail);
        Assert.Equal("u_ex260801.log:5", TestWindow.Focused);
    });
}
