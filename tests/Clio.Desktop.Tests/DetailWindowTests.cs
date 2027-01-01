using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Clio.Application;
using Clio.Import;
using Clio.Import.Tests;
using Clio.Presentation;
using Clio.Storage;
using Clio.Storage.Tests;

namespace Clio.Desktop.Tests;

/// <summary>002E：以實際檔案與系統鍵盤輸入走完匯入、回查、取消與關閉。</summary>
public sealed partial class RealImportTests
{
    private string RulesPath => Path.Combine(_root, "rules.json");

    private TestWindow Open(double width, double height, Func<ILogQueryService, ILogQueryService> queries) => new(width, height, picker =>
    {
        var rules = new JsonSourceRuleStore(RulesPath);
        var store = new DuckDbSessionStore(Sessions);
        return new(picker, new SourcePreparer(rules), new ImportService(store, rules), queries(store), TimeZoneInfo.Utc, store, rules);
    });

    private static Task Imported(TestWindow ui) => Until(() => ui.Shell is { IsResults: true, Explorer.IsLoading: false });

    /// <summary>以 Ctrl+O 選檔，進入確認畫面。</summary>
    private static async Task Pick(TestWindow ui, params string[] paths)
    {
        ui.Picker.Next = paths;
        await ui.Press(Key.LeftCtrl, Key.O);
        await Until(() => ui.Shell.IsPrepared);
        Assert.Equal("StartImportButton", TestWindow.Focused);
    }

    private static async Task MoveBack(TestWindow ui, string target)
    {
        for (var i = 0; i < 40 && TestWindow.Focused != target; i++)
        {
            await ui.Press(Key.LeftShift, Key.Tab);
        }

        Assert.Equal(target, TestWindow.Focused);
    }

    /// <summary>從清單以方向鍵移到指定列，按 Enter 開啟明細並等待載入。</summary>
    private static async Task OpenRow(TestWindow ui, string row)
    {
        if (!TestWindow.Focused.Contains(".log"))
        {
            await ui.Press(Key.Down);
        }

        await ui.Press(Key.Home);
        await ui.Move(Key.Down, row);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Explorer!.Detail?.Content is not null);
    }

    private static IEnumerable<DependencyObject> Walk(DependencyObject node) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(node))
            .SelectMany(i => Walk(VisualTreeHelper.GetChild(node, i))).Prepend(node);

    /// <summary>畫面上的文字、工具提示與輔助技術名稱。</summary>
    private static List<string> ScreenText(DependencyObject root) =>
    [
        .. Walk(root).SelectMany(n => new[]
        {
            n is TextBlock { IsVisible: true } block ? new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text : null,
            (n as TextBox)?.Text,
            (n as FrameworkElement)?.ToolTip?.ToString(),
            AutomationProperties.GetName(n),
            AutomationProperties.GetHelpText(n),
        }).OfType<string>().Where(t => t.Length > 0),
    ];

    private static string Fact(TestWindow ui, string name) =>
        ((RequestDetailContent)ui.Shell.Explorer!.Detail!.Content!).Facts.Single(f => f.Name == name).Value;

    private static string Place(TestWindow ui) => string.Join("｜", ui.Shell.Explorer!.Detail!.Row.Location.Select(l => l.Value));

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task E1_E2_details_are_reached_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var ui = Open(width, height);
        await Pick(ui, WriteSamples());
        await ui.Press(Key.Enter);
        await Imported(ui);
        await OpenRow(ui, "A.log:5");
        var panel = ui.Find<Border>("DetailPanel");
        var text = ScreenText(panel);
        foreach (var expected in new[] { "503", "/orders", "未記錄", "A.log", "第 5 行", "x-trace", "••••" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("t-7", text);
        Assert.Equal(0, ui.Find<ScrollViewer>("DetailScroll").ScrollableWidth);
        ui.Capture($"002e-e1-request-{width}x{height}");
        ui.Find<ScrollViewer>("DetailScroll").ScrollToEnd();
        await TestWindow.Idle();
        ui.Capture($"002e-e1-fields-{width}x{height}");

        await ui.Press(Key.Escape);
        Assert.Equal("A.log:5", TestWindow.Focused);
        await ui.Press(Key.LeftShift, Key.Tab);
        await ui.Press(Key.Right);
        await Imported(ui);
        await ui.Press(Key.Tab);
        await OpenRow(ui, "B.log:3");
        text = ScreenText(panel);
        foreach (var expected in new[] { "數值格式錯誤", "time-taken", "B.log", "第 3 行" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain(text, t => t.Contains("/cart") || t.Contains("bad"));
        ui.Capture($"002e-e2-issue-{width}x{height}");
        await ui.Press(Key.Escape);
        Assert.Equal("B.log:3", TestWindow.Focused);
        await Close(ui);
    });

    [Fact]
    public Task E3_sensitive_values_are_absent_from_screen_tooltips_and_clipboard() => UiThread.Run(async () =>
    {
        var ui = Open();
        await Pick(ui, Write("secret.log", SampleLogs.Sensitive));
        Check();
        await ui.Press(Key.Enter);
        await Imported(ui);
        await OpenRow(ui, "secret.log:2");
        Assert.Contains("/a%20b/%2e", ScreenText(ui.Find<Border>("DetailPanel")));
        Check();
        await Copy();
        ui.Find<ScrollViewer>("DetailScroll").ScrollToEnd();
        await TestWindow.Idle();
        ui.Capture("002e-e3-masked-1360x820");

        // 明細內容本身也可取得焦點。
        ui.Find<ScrollViewer>("DetailScroll").Focus();
        await Copy();
        await ui.Press(Key.Escape);

        ui.Shell.Explorer!.Tab = ExplorerTab.Issues;
        await Imported(ui);
        ui.Find<ListView>("IssueList").Focus();
        foreach (var line in new[] { 3, 4, 5, 6, 7 })
        {
            await OpenRow(ui, $"secret.log:{line}");
            Check();
            await Copy();
        }

        await Close(ui);

        void Check() => Assert.All(ScreenText(ui.Window), t => Assert.DoesNotContain(SampleLogs.Secret, t));

        // 沒有預設複製內容。只觀察剪貼簿的異動與擁有者，不讀寫內容，因此不影響使用者原有的資料。
        async Task Copy()
        {
            Assert.False(ApplicationCommands.Copy.CanExecute(null, Keyboard.FocusedElement));
            var before = GetClipboardSequenceNumber();
            await ui.Press(Key.LeftCtrl, Key.A);
            await ui.Press(Key.LeftCtrl, Key.C);
            AssertNotCopied(before);
        }
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task E4_failed_detail_is_retried_and_closed_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        GatedQueries queries = null!;
        var ui = Open(width, height, store => queries = new(store));
        await Pick(ui, WriteSamples());
        await ui.Press(Key.Enter);
        await Imported(ui);
        queries.BeforeDetail = _ => throw new IOException(SampleLogs.Secret);
        await ui.Press(Key.Down);
        await ui.Press(Key.Home);
        var row = TestWindow.Focused;
        await ui.Press(Key.Enter);
        var explorer = ui.Shell.Explorer!;
        await Until(() => explorer.Detail is { CanRetry: true });
        Assert.DoesNotContain(ScreenText(ui.Window), t => t.Contains(SampleLogs.Secret));
        ui.Capture($"002e-e4-retry-{width}x{height}");

        var gate = new TaskCompletionSource();
        queries.BeforeDetail = _ => gate.Task;
        await ui.Move(Key.Tab, "RetryDetailButton");
        await ui.Press(Key.Enter);
        // 重試按鈕隨即消失，焦點留在明細，Esc 才能關閉。
        Assert.Equal("DetailScroll", TestWindow.Focused);
        gate.SetResult();
        await Until(() => explorer.Detail!.Content is not null);
        Assert.Equal("DetailScroll", TestWindow.Focused);
        await ui.Press(Key.Escape);
        Assert.Null(explorer.Detail);
        Assert.Equal(row, TestWindow.Focused);
        await Close(ui);
    });

    [Fact]
    public Task E4_a_late_first_reply_does_not_replace_the_last_row() => UiThread.Run(async () =>
    {
        GatedQueries queries = null!;
        var ui = Open(1360, 820, store => queries = new(store));
        await Pick(ui, WriteSamples());
        await ui.Press(Key.Enter);
        await Imported(ui);
        var gate = new TaskCompletionSource();
        queries.BeforeDetail = key => key.LineNumber == 3 ? gate.Task : Task.CompletedTask;
        await ui.Press(Key.Down);
        await ui.Press(Key.Home);
        Assert.Equal("A.log:3", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await ui.Press(Key.Down);
        await Until(() => ui.Shell.Explorer!.Detail!.Content is not null);
        gate.SetResult();
        await Until(() => queries.Pending == 0);
        Assert.Contains("第 5 行", ScreenText(ui.Find<Border>("DetailPanel")));
        Assert.Equal("503", Fact(ui, "HTTP 狀態"));

        // 換頁籤與取代結果後，面板隨舊明細一起消失。
        ui.Shell.Explorer!.Tab = ExplorerTab.Issues;
        await Imported(ui);
        Assert.False(ui.Find<Border>("DetailPanel").IsVisible);
        ui.Shell.Explorer.Tab = ExplorerTab.Requests;
        await Imported(ui);
        ui.Find<ListView>("RequestList").Focus();
        await OpenRow(ui, "A.log:5");
        await Pick(ui, Write("next.log", SampleLogs.B));
        await ui.Press(Key.Enter);
        await Imported(ui);
        Assert.False(ui.Find<Border>("DetailPanel").IsVisible);
        Assert.Equal("1", ui.Find<TextBlock>("RequestCountText").Text);
        await Close(ui);
    });

    /// <summary>E5 與 E7 的完整流程，全程以鍵盤操作。系統設定為 125% 時另存截圖。</summary>
    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task E5_E7_full_keyboard_flow(int width, int height) => UiThread.Run(async () =>
    {
        var paging = Write(@"first\Paging.log", ["#Fields: sc-status cs-uri-stem", .. Enumerable.Range(1, 401).Select(n => $"{(n == 251 ? 503 : 200)} /item/{n}"), "broken"]);
        var second = Write(@"second\large.log", ["#Fields: date time cs-uri-stem sc-status",
            .. Enumerable.Range(1, 400_000).Select(n => $"2026-08-01 06:00:00 /item/{n} 200")]);
        var ui = Open(width, height);
        var dpi = GetDpiForWindow(new WindowInteropHelper(ui.Window).Handle);
        // 驗證流程指定縮放比例時，確認視窗真的套用。
        if (Environment.GetEnvironmentVariable("CLIO_EXPECTED_DPI") is { Length: > 0 } expected)
        {
            Assert.Equal(expected, $"{dpi}");
        }

        var size = $"{width}x{height}{(dpi == 96 ? "" : $"-{dpi * 100 / 96}pct")}";
        Assert.Equal("EmptyOpenButton", TestWindow.Focused);

        // 手動修正主機並勾選儲存，再匯入。
        await Pick(ui, paging);
        await MoveBack(ui, ui.Shell.Preparation!.Rows[0].HostLabel);
        // 測試電腦可能啟用中文輸入法。
        InputMethod.SetIsInputMethodEnabled((TextBox)Keyboard.FocusedElement, false);
        foreach (var key in new[] { Key.W, Key.E, Key.B, Key.D0, Key.D5 })
        {
            await ui.Press(key);
        }

        Assert.Equal("web05", ui.Shell.Preparation.Rows[0].Host.ToLowerInvariant());
        var host = ui.Shell.Preparation.Rows[0].Host;
        await MoveBack(ui, "SaveRulesBox");
        await ui.Press(Key.Space);
        Assert.True(ui.Shell.Preparation.SaveRules);
        await ui.Move(Key.Tab, "StartImportButton");
        await ui.Press(Key.Enter);
        await Imported(ui);
        var explorer = ui.Shell.Explorer!;
        Assert.Equal((401L, 1L), (explorer.RequestCount, explorer.IssueCount));

        // 切到問題頁再回來，翻到第 2 頁，開啟第 252 行。
        await MoveBack(ui, "SelectedTab");
        await ui.Press(Key.Right);
        await Imported(ui);
        Assert.Single(explorer.Issues);
        await ui.Press(Key.Left);
        await Imported(ui);
        await ui.Move(Key.Tab, "NextButton");
        await ui.Press(Key.Enter);
        await Imported(ui);
        for (var i = 0; i < 5 && !ui.Find<ListView>("RequestList").IsKeyboardFocusWithin; i++)
        {
            await ui.Press(Key.LeftShift, Key.Tab);
        }

        await ui.Press(Key.Down);
        await ui.Press(Key.Home);
        for (var i = 0; i < 50; i++)
        {
            await ui.Press(Key.Down);
        }

        Assert.Equal("Paging.log:252", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await Until(() => explorer.Detail?.Content is not null);
        Assert.Equal("503", Fact(ui, "HTTP 狀態"));
        Assert.Equal($"未指定環境｜{host}｜手動指定｜未指定站台｜Paging.log｜第 252 行", Place(ui));
        var close = ui.Find<Button>("CloseDetailButton");
        var content = (FrameworkElement)ui.Window.Content;
        Assert.True(new Rect(content.RenderSize).Contains(
            close.TransformToAncestor(content).TransformBounds(new Rect(close.RenderSize))));
        ui.Capture($"002e-e5-detail-{size}", dpi / 96d);
        var focused = TestWindow.Focused;
        var before = State();

        // 第二次匯入途中取消。
        await Pick(ui, second);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Progress.RequestCount > 0);
        await ui.Move(Key.Tab, "CancelImportButton");
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.IsResults);
        Assert.Equal("匯入已取消", ui.Shell.Notice!.Title);
        Assert.Equal(before, State());
        Assert.Equal(focused, TestWindow.Focused);
        ui.Capture($"002e-e7-canceled-{size}", dpi / 96d);
        await ui.Press(Key.Escape);
        Assert.Equal("Paging.log:252", TestWindow.Focused);

        // 取消後輸入檔可立即移動，以 Alt+F4 結束後暫存清空，只留選定的規則。
        File.Move(second, second + ".moved");
        var closed = false;
        ui.Window.Closed += (_, _) => closed = true;
        await ui.Press(Key.LeftAlt, Key.F4);
        await Until(() => closed);
        File.Move(paging, paging + ".moved");
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));
        Assert.Equal(["Logs", "Sessions", "rules.json"], Directory.GetFileSystemEntries(_root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var rules = await new JsonSourceRuleStore(RulesPath).LoadAsync(default);
        Assert.Equal([new(Path.GetDirectoryName(paging)!, null, host, null)], rules.Folders);
        Assert.Empty(rules.ServerIps);

        (string, string, string, string, object?) State() => (explorer.Selection.Scope.ToString(), ui.Find<TextBlock>("RangeText").Text,
            ui.Find<TextBlock>("SelectionSummary").Text, Place(ui), ui.Find<ListView>("RequestList").SelectedItem);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task E6_a_failure_is_traced_across_hosts(int width, int height) => UiThread.Run(async () =>
    {
        var samples = SampleData.M();
        var paths = samples.Select(f => Write($@"{f.Source.Id}\{f.Source.DisplayName}", SampleLogs.Text(f).Split('\n'))).ToArray();
        var ui = Open(width, height);
        await Pick(ui, paths);
        foreach (var (row, file) in ui.Shell.Preparation!.Rows.Zip(samples))
        {
            row.Environment = file.Source.Attribution.Environment ?? "";
            if (file.Source.Attribution is { Host: { } host, Evidence: not HostEvidence.ComputerName } attribution)
            {
                (row.Host, row.Site) = (host, attribution.Site!);
            }
        }

        await ui.Press(Key.Enter);
        await Imported(ui);
        var explorer = ui.Shell.Explorer!;
        Assert.Equal((18L, 4L), (explorer.RequestCount, explorer.IssueCount));
        explorer.Selection.Root.ToggleCommand.Execute();
        foreach (var node in explorer.Selection.Root.Children.Single(n => n.Name == "Production").Children.Where(n => n.Name is "WEB01" or "WEB03"))
        {
            node.ToggleCommand.Execute();
        }

        await Imported(ui);
        Assert.Equal((12L, 2L), (explorer.RequestCount, explorer.IssueCount));
        ui.Find<ListView>("RequestList").Focus();
        await OpenRow(ui, "u_ex260801.log:7");
        // M1 第 7 行時間較晚，第一個第 7 行是 M5 的失敗請求。
        Assert.Equal(("500", "1,824 ms"), (Fact(ui, "HTTP 狀態"), Fact(ui, "耗時")));
        Assert.Equal("Production｜WEB03｜s-computername｜W3SVC1｜u_ex260801.log｜第 7 行", Place(ui));
        ui.Capture($"002e-e6-failure-{width}x{height}");
        await ui.Press(Key.Escape);
        await ui.Press(Key.Up);
        await ui.Press(Key.Enter);
        await Until(() => explorer.Detail?.Content is not null);
        Assert.Equal("200", Fact(ui, "HTTP 狀態"));
        Assert.Equal("Production｜WEB01｜s-computername｜W3SVC1｜u_ex260801.log｜第 6 行", Place(ui));

        await ui.Press(Key.Escape);
        explorer.Tab = ExplorerTab.Issues;
        await Imported(ui);
        ui.Find<ListView>("IssueList").Focus();
        await OpenRow(ui, "u_ex260801.log:6");
        Assert.Equal("Production｜WEB03｜s-computername｜W3SVC1｜u_ex260801.log｜第 6 行", Place(ui));
        ui.Capture($"002e-e6-issue-{width}x{height}");
        await Close(ui);
    });

    /// <summary>其他程式可能同時使用剪貼簿，只有由測試程序寫入才算失敗。</summary>
    private static void AssertNotCopied(uint before)
    {
        if (GetClipboardSequenceNumber() != before)
        {
            _ = GetWindowThreadProcessId(GetClipboardOwner(), out var owner);
            Assert.NotEqual((uint)Environment.ProcessId, owner);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern nint GetClipboardOwner();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
