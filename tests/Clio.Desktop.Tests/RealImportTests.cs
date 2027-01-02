using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Application;
using Clio.Import;
using Clio.Presentation;
using Clio.Storage;

namespace Clio.Desktop.Tests;

/// <summary>002C：主視窗接上真實的檔案匯入與 DuckDB。</summary>
public sealed partial class RealImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"clio 視窗 {Guid.NewGuid():N}");

    private string Logs => Path.Combine(_root, "Logs");

    private string Sessions => Path.Combine(_root, "Sessions");

    public RealImportTests() => Directory.CreateDirectory(Logs);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, params IEnumerable<string> lines)
    {
        var path = Path.Combine(Logs, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }

    /// <summary>docs/tasks/001-w3c-parser.md 的 A.log 與 B.log。</summary>
    private string[] WriteSamples() =>
    [
        Write("A.log", "#Version: 1.0", "#Fields: date time cs-uri-stem sc-status time-taken sc-bytes",
            "2026-08-01 14:00:00 /orders 200 0 4294967296", "#Fields: sc-status cs-uri-stem time-taken x-trace",
            "503 /orders - t-7", "500 /broken", "200 /health 8 t-9"),
        Write("B.log", "404 /orphan 1 t-0", "#Fields: cs-uri-stem sc-status time-taken", "/cart 500 bad", "/cart 500 12"),
    ];

    private TestWindow Open(double width = 1360, double height = 820, Func<IAnalysisQueryService, IAnalysisQueryService>? analysis = null) => new(width, height, picker =>
    {
        var rules = new JsonSourceRuleStore(Path.Combine(_root, "rules.json"));
        var store = new DuckDbSessionStore(Sessions);
        return new(picker, new SourcePreparer(rules), new ImportService(store, rules), store, TimeZoneInfo.Utc, store, rules, analysis?.Invoke(store) ?? store);
    });

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 1000, "等待逾時。");
            await Task.Delay(20);
        }

        await TestWindow.Idle();
    }

    private static Task Ready(TestWindow ui) => Until(() => ui.Shell.CanOpen && ui.Shell.Explorer is null or { IsLoading: false });

    /// <summary>關閉會先清理暫存，等視窗真正關閉。</summary>
    private static async Task Close(TestWindow ui)
    {
        var closed = false;
        ui.Window.Closed += (_, _) => closed = true;
        ui.Window.Close();
        await Until(() => closed);
    }

    private static async Task Drop(TestWindow ui, params string[] paths)
    {
        var constructor = typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Single();
        var args = (DragEventArgs)constructor.Invoke(
            [new DataObject(DataFormats.FileDrop, paths), DragDropKeyStates.None, DragDropEffects.Copy, ui.Window, new Point()]);
        args.RoutedEvent = UIElement.DropEvent;
        ui.Window.RaiseEvent(args);
        await Ready(ui);
    }

    [Fact]
    public Task C1_open_drop_and_folder_import_real_files() => UiThread.Run(async () =>
    {
        var paths = WriteSamples();
        var ui = Open();
        ui.Picker.Next = [paths[0]];
        await ui.Press(Key.LeftCtrl, Key.O);
        await Ready(ui);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.IsResults && !ui.Shell.Explorer!.IsLoading);
        Assert.Equal((3L, 1L), (ui.Shell.Explorer!.RequestCount, ui.Shell.Explorer.IssueCount));

        await Drop(ui, paths);
        Assert.Equal(ShellPhase.Prepared, ui.Shell.Phase);
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults && !ui.Shell.Explorer!.IsLoading);
        Assert.Equal(("4", "3"), (ui.Find<TextBlock>("RequestCountText").Text, ui.Find<TextBlock>("IssueCountText").Text));
        ui.Capture("c1-results-1360x820");

        ui.Picker.Next = [Logs];
        await ui.Press(Key.LeftCtrl, Key.LeftShift, Key.O);
        await Ready(ui);
        Assert.True(ui.Find<CheckBox>("RecursiveBox").IsVisible);
        ui.Shell.BackCommand.Execute();
        Assert.Equal(4, ui.Shell.Explorer!.Requests.Count);

        await Close(ui);
        Assert.Empty(Directory.GetDirectories(Sessions));
    });

    [Fact]
    public Task C3_large_import_keeps_the_window_responsive_and_closing_cleans_up() => UiThread.Run(async () =>
    {
        var large = Write("large.log", ["#Fields: date time cs-uri-stem sc-status",
            .. Enumerable.Range(1, 400_000).Select(n => $"2026-08-01 06:00:00 /item/{n} 200")]);
        var ui = Open();
        await Drop(ui, WriteSamples());
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults);

        await Drop(ui, large);
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.Progress.RequestCount > 0);
        ui.Capture("c3-importing-1360x820");
        await ui.Press(Key.Tab);
        Assert.Equal("CancelImportButton", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.IsResults);
        Assert.Equal("匯入已取消", ui.Shell.Notice!.Title);
        Assert.Equal(4, ui.Find<ListView>("RequestList").Items.Count);
        ui.Capture("c3-canceled-1360x820");

        // 匯入中直接關閉視窗。
        await Drop(ui, large);
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.Progress.RequestCount > 0);
        await Close(ui);
        Assert.Empty(Directory.GetDirectories(Sessions));
        File.Move(large, large + ".moved");
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task C7_C8_changes_and_saved_rules_are_visible(int width, int height) => UiThread.Run(async () =>
    {
        var mixed = Write(@"web1\mixed.log", ["#Fields: s-computername cs-uri-stem", .. Enumerable.Range(1, 300).Select(n => $"WEB01 /{n}"), "WEB02 /x"]);
        var unknown = Write(@"web2\u_ex.log", "#Fields: s-ip cs-uri-stem", "192.0.2.10 /a");
        var ui = Open(width, height);
        await Drop(ui, mixed, unknown);
        ui.Shell.Preparation!.Rows[1].Host = "WEB05";
        ui.Shell.Preparation.SaveRules = true;
        await TestWindow.Idle();
        Assert.Equal(2, ui.Find<ItemsControl>("RuleItems").Items.Count);
        ui.Capture($"c8-rules-{width}x{height}");

        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults);
        Assert.Equal($"{mixed}：主機名稱衝突，目前未指定主機", Assert.Single(ui.Find<ItemsControl>("NoticeDetails").Items));
        Assert.True(ui.Find<ItemsControl>("NoticeDetails").IsVisible);
        ui.Capture($"c7-changed-{width}x{height}");

        await Drop(ui, Logs);
        Assert.Equal("資料夾規則", ui.Shell.Preparation!.Rows[1].Evidence);
        var expander = ui.Find<Expander>("SavedRulesExpander");
        Assert.True(expander.IsVisible);
        expander.IsExpanded = true;
        await TestWindow.Idle();
        Assert.Equal(2, ui.Find<ItemsControl>("SavedRuleItems").Items.Count);
        ui.Capture($"c8-saved-{width}x{height}");

        // 鍵盤可到達並移除。
        ui.Find<CheckBox>("SaveRulesBox").Focus();
        await ui.Move(Key.Tab, "Button");
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Preparation.SavedRules.Count == 1);
        Assert.Equal("IP 對照", ui.Shell.Preparation.Rows[1].Evidence);
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task Saved_site_rule_is_labelled_in_the_table_and_the_detail(int width, int height) => UiThread.Run(async () =>
    {
        const string label = "s-computername，站台套用已儲存的規則";
        string[] paths =
        [
            .. new[] { "WEB01", "WEB02" }.Select(host => Write(
                $@"{host}\W3SVC9\u_ex.log", "#Fields: date time s-computername cs-uri-stem sc-status", $"2026-08-01 06:00:00 {host} /orders 500")),
        ];
        // 兩個資料夾都有 WEB01 的規則，只有第一個檔案的主機相符。
        await new JsonSourceRuleStore(Path.Combine(_root, "rules.json")).SaveAsync(
            new([.. paths.Select(p => new FolderRule(Path.GetDirectoryName(p)!, "Production", "WEB01", "SHOP"))], []), default);
        var ui = Open(width, height);
        await Drop(ui, paths);
        Assert.Equal([("SHOP", label), ("W3SVC9", "s-computername")], ui.Shell.Preparation!.Rows.Select(r => (r.Site, r.Evidence)));
        ui.Capture($"site-rule-table-{width}x{height}");

        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.IsResults && !ui.Shell.Explorer!.IsLoading);
        Assert.Null(ui.Shell.Notice);
        ui.Find<ListView>("RequestList").SelectedIndex = 0;
        ui.Shell.Explorer!.OpenDetailCommand.Execute();
        await Until(() => ui.Shell.Explorer.Detail?.Content is not null);
        Assert.Contains(new("站台", "SHOP"), ui.Shell.Explorer.Requests[0].Location);
        Assert.Contains(new("辨識依據", label), ui.Shell.Explorer.Requests[0].Location);
        ui.Capture($"site-rule-detail-{width}x{height}");
        await Close(ui);
    });
}
