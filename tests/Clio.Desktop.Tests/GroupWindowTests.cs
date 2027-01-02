using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Clio.Application.Tests;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

/// <summary>003D：分組比較的畫面與鍵盤操作。</summary>
public sealed partial class RealImportTests
{
    private static Task Grouped(AnalysisViewModel analysis) => Until(() => analysis is { IsLoading: false, CanRetry: false, Groups.Panel.IsReady: true });

    private static string Ranking(AnalysisViewModel analysis) =>
        string.Join("；", analysis.Groups.Rows.Select(r => $"{r.Name} {r.Baseline} {r.ErrorRate} {r.Matches}"));

    private static async Task Capture(TestWindow ui, string element, string name)
    {
        ui.Find<FrameworkElement>(element).BringIntoView();
        await TestWindow.Idle();
        AssertFits(ui);
        ui.Capture(name);
    }

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task T_D1_D2_D4_narrow_and_go_back_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var size = $"{width}x{height}";
        var (ui, analysis) = await OpenT(width, height);
        await ui.Click(ui.Find<TabItem>("AnalysisTab"));
        await Grouped(analysis);
        Assert.Equal("正式 / WEB01 4 25.00% 4；正式 / WEB02 3 50.00% 3；測試 / WEB01 1 100.00% 1", Ranking(analysis));
        await Capture(ui, "GroupList", $"003d-01-all-hosts-{size}");

        analysis.MoveTo(1, extend: false);
        analysis.CommitSelection();
        analysis.OnlyServerErrorsCommand.Execute();
        await Grouped(analysis);

        // 改依 URL 分組，選取 /pay。聚焦不改變條件。
        ui.Find<RadioButton>("ByUriButton").Focus();
        await ui.Press(Key.Space);
        await Grouped(analysis);
        Assert.Equal("/pay 4 66.67% 2", Ranking(analysis));
        await ui.Move(Key.Tab, "Group:/pay");
        await TestWindow.Idle();
        Assert.Equal(("/pay", false), (ui.Find<TextBox>("GroupNameBox").Text, analysis.HasUri));
        await Capture(ui, "GroupList", $"003d-02-before-url-{size}");

        // 套用後按鈕停用，由「回上一步」接住焦點。
        ui.Find<Button>("ApplyGroupButton").Focus();
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("URL：/pay", "/pay", "BackButton"), (analysis.UriTag, ui.Find<TextBox>("UriBox").Text, TestWindow.Focused));
        await Capture(ui, "GroupList", $"003d-03-after-url-{size}");

        ui.Find<RadioButton>("ByHostButton").Focus();
        await ui.Press(Key.Space);
        await Grouped(analysis);
        Assert.Equal("正式 / WEB01 2 50.00% 1；正式 / WEB02 2 100.00% 1", Ranking(analysis));
        await ui.Move(Key.Tab, "Group:正式 / WEB01");
        await ui.Press(Key.Down);
        Assert.Equal("Group:正式 / WEB02", TestWindow.Focused);
        Assert.True(ui.Shell.Explorer!.Selection.Scope.IsAll);
        await Capture(ui, "GroupList", $"003d-04-hosts-{size}");
        await AssertNameStays(ui, "正式 / WEB02", mustScroll: width == 560, $"003d-09-scrolled-right-{size}");

        ui.Find<Button>("ApplyGroupButton").Focus();
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("正式 / WEB02 2 100.00% 1", "WEB02", 3L), (Ranking(analysis), ui.Shell.Explorer.Selection.Chips.Single().Name, ui.Shell.Explorer.RequestCount));
        Assert.Equal("BackButton", TestWindow.Focused);
        await Capture(ui, "GroupList", $"003d-05-narrowed-{size}");

        // 回到原本那一組，再回到 URL 分組。
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("正式 / WEB01 2 50.00% 1；正式 / WEB02 2 100.00% 1", "Group:正式 / WEB02"), (Ranking(analysis), TestWindow.Focused));
        Assert.True(ui.Shell.Explorer.Selection.Scope.IsAll);
        var trace = new List<string>();
        void Log(string at) => trace.Add($"{at}: focus={TestWindow.Focused} enabled={ui.Find<Button>("BackButton").IsEnabled} back={analysis.BackText} uri={analysis.HasUri} dim={analysis.Groups.Dimension} loading={analysis.IsLoading}");
        Log("before");
        var back = ui.Find<Button>("BackButton");
        back.Click += (_, _) => Log("click");
        Keyboard.AddGotKeyboardFocusHandler(Window.GetWindow(back), (_, e) => trace.Add($"got {e.NewFocus} from {e.OldFocus} {string.Join("<", new System.Diagnostics.StackTrace().GetFrames().Select(f => f.GetMethod()?.Name).Where(n => n is not null).Skip(1).Take(40))}"));
        Log("focus returned " + back.Focus());
        await ui.Press(Key.Enter);
        Log("pressed");
        await Grouped(analysis);
        Log("grouped");
        Assert.Fail(string.Join("\n", trace));
        await Grouped(analysis);
        Assert.Equal(("/pay 4 66.67% 2", "Group:/pay", false, true), (Ranking(analysis), TestWindow.Focused, analysis.HasUri, analysis.HasPeriod));
        Assert.False(ui.Find<Button>("BackButton").IsEnabled);
        await Capture(ui, "GroupList", $"003d-06-back-{size}");
        await Close(ui);
    });

    /// <summary>以右鍵捲到最右，「符合」欄完整可見，名稱仍在最左且畫在數字上方。</summary>
    private static async Task AssertNameStays(TestWindow ui, string name, bool mustScroll, string capture)
    {
        for (var i = 0; i < 6; i++)
        {
            await ui.Press(Key.Right);
        }

        ui.Capture(capture);
        var row = Assert.IsType<ListViewItem>(Keyboard.FocusedElement);
        var scroll = Ancestors(row).OfType<ScrollViewer>().First();
        Assert.Equal((mustScroll, scroll.ScrollableWidth), (scroll.HorizontalOffset > 0, scroll.HorizontalOffset));
        foreach (var text in Descendants(row).OfType<TextBlock>().Where(t => t.Text == name))
        {
            var left = text.TranslatePoint(default, scroll).X;
            Assert.InRange(left, 0, 20);
            Assert.Same(text, Ancestors((DependencyObject)scroll.InputHitTest(text.TranslatePoint(new(text.ActualWidth / 2, text.ActualHeight / 2), scroll))).FirstOrDefault(a => a == text));
            // 欄名也留在原處，標題列本身有 2 DIP 的內距。
            var header = Descendants(scroll).OfType<GridViewColumnHeader>().Single(h => h.Content is "環境 / 主機");
            Assert.InRange(header.TranslatePoint(default, scroll).X, -0.5, 2.5);
        }

        Assert.Single(Descendants(row).OfType<TextBlock>(), t => t.Text == name);
        var last = Descendants(scroll).OfType<GridViewColumnHeader>().Single(h => h.Content is "符合");
        Assert.True(last.TranslatePoint(new(last.ActualWidth, 0), scroll).X <= scroll.ViewportWidth + 0.5);
        for (var i = 0; i < 6; i++)
        {
            await ui.Press(Key.Left);
        }

        Assert.Equal((0, "Group:" + name), (scroll.HorizontalOffset, TestWindow.Focused));
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject? from)
    {
        for (; from is not null; from = VisualTreeHelper.GetParent(from))
        {
            yield return from;
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            yield return child;
            foreach (var next in Descendants(child))
            {
                yield return next;
            }
        }
    }

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task T_D3_long_paths_and_pages_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var longPath = "/api/" + string.Concat(Enumerable.Repeat("very-long-segment%20%2F", 20)) + "end";
        var path = Write("many.log", ["#Fields: cs-uri-stem sc-status", $"{longPath} 500", $"{longPath} 500",
            .. Enumerable.Range(0, 133).Select(n => $"/p/{n:000} 200")]);
        var ui = Open(width, height);
        ui.Picker.Next = [path];
        ui.Shell.OpenFilesCommand.Execute();
        await Ready(ui);
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults);
        ui.Shell.Explorer!.Tab = ExplorerTab.Analysis;
        var analysis = ui.Shell.Explorer.Analysis!;
        await Grouped(analysis);
        ui.Find<RadioButton>("ByUriButton").Focus();
        await ui.Press(Key.Space);
        await Grouped(analysis);

        // 長路徑在下方以原字串完整顯示，可用鍵盤到達並捲動。
        await ui.Move(Key.Tab, "Group:" + longPath);
        var box = ui.Find<TextBox>("GroupNameBox");
        Assert.Equal(longPath, box.Text);
        await ui.Move(Key.Tab, "選取的組的完整名稱");
        await ui.Press(Key.LeftCtrl, Key.End);
        Assert.Equal(longPath.Length, box.CaretIndex);
        await Capture(ui, "GroupNameBox", $"003d-07-long-path-{width}x{height}");

        Assert.Equal(("1 / 3", "1–50 / 134 組"), (ui.Find<TextBlock>("GroupPageText").Text, ui.Find<TextBlock>("GroupRangeText").Text));
        ui.Find<Button>("NextGroupsButton").Focus();
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal(("2 / 3", "NextGroupsButton"), (ui.Find<TextBlock>("GroupPageText").Text, TestWindow.Focused));
        await ui.Press(Key.Enter);
        await Grouped(analysis);
        Assert.Equal((34, "PreviousGroupsButton"), (analysis.Groups.Rows.Count, TestWindow.Focused));
        await Capture(ui, "PreviousGroupsButton", $"003d-08-last-page-{width}x{height}");

        // 換排序回到第一頁。
        ui.Find<ComboBox>("SortBox").Focus();
        await ui.Press(Key.Down);
        await Grouped(analysis);
        Assert.Equal(("1 / 3", 1), (ui.Find<TextBlock>("GroupPageText").Text, analysis.Groups.SortIndex));
        await Close(ui);
    });
}
