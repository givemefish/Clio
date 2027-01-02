using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Clio.Demo;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

/// <summary>以 UI Automation 的 Peer 核對輔助技術看得到的內容。</summary>
public class AccessibilityTests
{
    [Fact]
    public Task N1_lists_and_filter_bar_are_exposed() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.MultiHost);
        var explorer = ui.Shell.Explorer!;
        explorer.Selection.Root.Children[0].ToggleCommand.Execute();
        await TestWindow.Idle();

        var tree = Tree(ui);
        foreach (var id in new[] { "SourceTree", "Tabs", "FilterBar", "Chips", "ClearFilterButton", "RequestList" })
        {
            Assert.Single(tree, p => p.GetAutomationId() == id);
        }

        Assert.DoesNotContain(tree, p => p.GetAutomationId() == "IssueList");
        Assert.Contains(tree, p => p.GetName() == explorer.Requests[0].AccessibleName);
        var remove = tree.Single(p => p is ButtonAutomationPeer && p.GetName() == explorer.Selection.Chips[0].RemoveText);
        Assert.Equal((3, 1), (explorer.RequestCount, explorer.IssueCount));

        ((IInvokeProvider)remove.GetPattern(PatternInterface.Invoke)).Invoke();
        await TestWindow.Idle();
        Assert.NotEqual(3, explorer.RequestCount);

        explorer.Tab = ExplorerTab.Issues;
        await TestWindow.Idle();
        tree = Tree(ui);
        Assert.Single(tree, p => p.GetAutomationId() == "IssueList");
        Assert.Single(tree, p => p.GetAutomationId() == "FilterBar");
        Assert.DoesNotContain(tree, p => p.GetAutomationId() == "RequestList");
    });

    [Fact]
    public Task N2_toggle_pattern_and_mouse_change_the_filter_once() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.MultiHost);
        var explorer = ui.Shell.Explorer!;

        async Task Expect(string name, ToggleState state, long requests, long issues)
        {
            await TestWindow.Idle();
            Assert.Equal((state, requests, issues), (Toggle(ui, name).ToggleState, explorer.RequestCount, explorer.IssueCount));
            Assert.Equal(requests, explorer.Requests.Count);
        }

        Toggle(ui, "Production").Toggle();
        await Expect("Production", ToggleState.Off, 3, 1);
        await Expect("全部來源", ToggleState.Indeterminate, 3, 1);
        Toggle(ui, "WEB01").Toggle();
        await Expect("Production", ToggleState.Indeterminate, 11, 2);

        // 部分勾選時切換改為全選。
        Toggle(ui, "Production").Toggle();
        await Expect("Production", ToggleState.On, 18, 4);

        await ui.Click(Box(ui, "WEB01"));
        await Expect("WEB01", ToggleState.Off, 10, 3);
        await ui.Click(Box(ui, "Production"));
        await Expect("Production", ToggleState.On, 18, 4);
    });

    [Fact]
    public Task Item_names_are_readable_text() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Open(DemoScenario.MultiHost, folder: true);
        ui.Shell.Preparation!.Rows[3].Host = "WEB05";
        ui.Shell.Preparation.SaveRules = true;
        await TestWindow.Idle();
        var tree = Tree(ui);
        Assert.Contains(tree, p => p.GetName() == "readme.txt：不是 .log 檔案");
        AssertReadable(tree);

        ui.Shell.StartImportCommand.Execute();
        await TestWindow.Idle();
        var explorer = ui.Shell.Explorer!;
        explorer.Selection.Root.Children[0].ToggleCommand.Execute();
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();
        tree = Tree(ui);
        Assert.Contains(tree, p => p.GetName() == "主機：UAT01");
        AssertReadable(tree);
    });

    internal static void AssertReadable(List<AutomationPeer> tree) => Assert.DoesNotContain(
        tree, p => p.GetName().Contains("Clio.", StringComparison.Ordinal) || p.GetName().Contains('{'));

    private static IToggleProvider Toggle(TestWindow ui, string name) =>
        (IToggleProvider)BoxPeer(ui, name).GetPattern(PatternInterface.Toggle);

    private static CheckBox Box(TestWindow ui, string name) => (CheckBox)BoxPeer(ui, name).Owner;

    private static CheckBoxAutomationPeer BoxPeer(TestWindow ui, string name) =>
        Tree(ui).OfType<CheckBoxAutomationPeer>().First(p => p.GetName() == name);

    internal static List<AutomationPeer> Tree(TestWindow ui) =>
        [.. Walk(UIElementAutomationPeer.CreatePeerForElement(ui.Window))];

    private static IEnumerable<AutomationPeer> Walk(AutomationPeer peer)
    {
        // 測試環境沒有輔助技術連線，Peer 不會自動更新子項目，每一層都要重設快取。
        peer.ResetChildrenCache();
        return (peer.GetChildren() ?? []).SelectMany(Walk).Prepend(peer);
    }
}
