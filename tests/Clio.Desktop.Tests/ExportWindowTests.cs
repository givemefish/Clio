using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Clio.Export;
using Clio.Import;
using Clio.Import.Tests;
using Clio.Presentation;
using Clio.Storage;

namespace Clio.Desktop.Tests;

/// <summary>005D：以系統鍵盤操作匯出畫面，再核對寫出的檔案。</summary>
public sealed partial class RealImportTests
{
    private readonly FakeExportPicker _exportPicker = new();
    private GatedExport _exports = null!;

    private string ExportPath(string name) => Path.Combine(_root, name);

    private TestWindow OpenWithExport(double width, double height) => new(width, height, picker =>
    {
        var rules = new JsonSourceRuleStore(RulesPath);
        var store = new DuckDbSessionStore(Sessions);
        _exports = new(store);
        return new(picker, new SourcePreparer(rules), new ImportService(store, rules), store, TimeZoneInfo.Utc, store, rules, store,
            exports: new(_exports, new ExportService(_exports), _exportPicker, [Sessions]));
    });

    private static Task Previewed(TestWindow ui) => Until(() => ui.Shell.Export!.Preview.IsReady);

    private static async Task Show(TestWindow ui, string name, string file, double scale)
    {
        ui.Find<FrameworkElement>(name).BringIntoView();
        await TestWindow.Idle();
        ui.Capture(file, scale);
    }

    /// <summary>可見的控制項都沒有超出匯出頁的左右兩側。預覽表格另有水平捲軸。</summary>
    private static void AssertExportInside(TestWindow ui)
    {
        var page = ui.Find<ExportView>("ExportPage");
        foreach (var control in Walk(page).OfType<Control>().Where(c => c is Button or CheckBox or ComboBox or ListView && c.IsVisible))
        {
            var bounds = control.TransformToAncestor(page).TransformBounds(new Rect(control.RenderSize));
            Assert.True(bounds.Left >= 0 && bounds.Right <= page.ActualWidth, $"{control.Name} {bounds}");
        }

        Assert.Equal(0, ui.Find<ScrollViewer>("ExportScroll").ScrollableWidth);
    }

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task X_D1_D4_export_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var log = Write("source.log", SourceSamples.Log);
        var ui = OpenWithExport(width, height);
        var scale = GetDpiForWindow(new WindowInteropHelper(ui.Window).Handle) / 96d;
        var size = $"{width}x{height}";
        await Pick(ui, log);
        await ui.Press(Key.Enter);
        await Imported(ui);
        await ui.Move(Key.Tab, "ExportButton");
        ui.Capture($"005d-01-entry-{size}", scale);

        await ui.Press(Key.Enter);
        await Previewed(ui);
        Assert.Equal("DatasetBox", TestWindow.Focused);
        Assert.False(ui.Find<ListView>("RequestList").IsVisible);
        AssertExportInside(ui);
        ui.Capture($"005d-02-export-{size}", scale);
        var list = ui.Find<ListView>("PreviewList");
        Assert.Equal((5, 15), (list.Items.Count, ((GridView)list.View).Columns.Count));

        await ui.Press(Key.Tab);
        Assert.Equal("FormatBox", TestWindow.Focused);
        await ui.Press(Key.Down);
        Assert.Equal("Excel（XLSX）", ui.Find<ComboBox>("FormatBox").SelectedItem);

        // 每組欄位只停一次，組內以方向鍵移動。
        await ui.Press(Key.Tab);
        Assert.Equal("Field:source_id", TestWindow.Focused);
        await ui.Press(Key.Right);
        Assert.NotEqual("Field:source_id", TestWindow.Focused);
        await ui.Press(Key.Tab);
        Assert.Equal("Field:peer_ip", TestWindow.Focused);
        var offset = ui.Find<ScrollViewer>("ExportScroll").VerticalOffset;
        await ui.Press(Key.Space);
        await Previewed(ui);
        await TestWindow.Idle();
        Assert.Equal(("Field:peer_ip", offset), (TestWindow.Focused, ui.Find<ScrollViewer>("ExportScroll").VerticalOffset));
        Assert.Equal(16, ((GridView)list.View).Columns.Count);
        await Show(ui, "SourceFieldItems", $"005d-03-fields-{size}", scale);
        Assert.Contains("10.0.0.2", ScreenText(list));
        Assert.DoesNotContain(ScreenText(ui.Find<ExportView>("ExportPage")), t => t.Contains(SampleLogs.Secret));

        Assert.False(ui.Find<Button>("ExportFileButton").IsEnabled);
        Assert.True(ui.Find<TextBlock>("ConfirmHint").IsVisible);
        await ui.Move(Key.Tab, "ConfirmBox");
        await ui.Press(Key.Space);
        Assert.False(ui.Find<TextBlock>("ConfirmHint").IsVisible);
        ui.Capture($"005d-04-confirm-{size}", scale);

        var tree = AccessibilityTests.Tree(ui);
        AccessibilityTests.AssertReadable(tree);
        foreach (var name in new[] { "要匯出的資料", "檔案格式", "對端 IP，peer_ip，可能含個資", "時間（UTC），time_utc", "我已確認要匯出這些欄位", "選擇位置並匯出", "匯出預覽", "來源：全部來源" })
        {
            Assert.Contains(tree, p => p.GetName() == name);
        }

        Assert.DoesNotContain(tree, p => p.GetAutomationId() == "RequestList" && p.IsControlElement());

        _exportPicker.Next = new(ExportPath("out.xlsx"), false);
        await ui.Press(Key.Tab);
        Assert.Equal("ExportFileButton", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Export is { HasResult: true, IsBusy: false });
        await TestWindow.Idle();
        Assert.Equal("ResultCard", TestWindow.Focused);
        Assert.Equal($"匯出完成，已寫入 5 筆。，{ExportPath("out.xlsx")}", AutomationProperties.GetName(ui.Find<UserControl>("ResultCard")));
        Assert.Contains(AccessibilityTests.Tree(ui), p => p.GetName().StartsWith("匯出完成", StringComparison.Ordinal));
        Assert.Equal("PK"u8.ToArray(), File.ReadAllBytes(ExportPath("out.xlsx"))[..2]);
        AssertExportInside(ui);
        ui.Capture($"005d-05-completed-{size}", scale);

        // 匯出畫面開啟期間不能開檔。
        await ui.Press(Key.LeftCtrl, Key.O);
        Assert.Equal(1, ui.Picker.FileCalls);
        await ui.Press(Key.Escape);
        Assert.Equal("ExportButton", TestWindow.Focused);
        Assert.Equal(5, ui.Find<ListView>("RequestList").Items.Count);

        // 解析問題頁說明不適用的條件。
        ui.Shell.Explorer!.Tab = ExplorerTab.Issues;
        await Imported(ui);
        ui.Find<Button>("ExportButton").Focus();
        await ui.Press(Key.Enter);
        await Previewed(ui);
        Assert.True(ui.Find<TextBlock>("IssueNote").IsVisible);
        Assert.Equal(8, ((GridView)list.View).Columns.Count);
        ui.Capture($"005d-06-issues-{size}", scale);

        // 沒有選取欄位時說明原因。
        foreach (var field in ui.Shell.Export!.BasicFields)
        {
            field.IsSelected = false;
        }

        await Show(ui, "NoFieldsText", $"005d-07-no-fields-{size}", scale);
        Assert.True(ui.Find<TextBlock>("NoFieldsText").IsVisible);
        Assert.False(ui.Find<Button>("ExportFileButton").IsEnabled);
        await Close(ui);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(560, 480)]
    public Task X_D3_cancel_fail_retry_and_close_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var ui = OpenWithExport(width, height);
        var scale = GetDpiForWindow(new WindowInteropHelper(ui.Window).Handle) / 96d;
        var size = $"{width}x{height}";
        await Pick(ui, WriteSamples());
        await ui.Press(Key.Enter);
        await Imported(ui);
        ui.Find<Button>("ExportButton").Focus();
        await ui.Press(Key.Enter);
        await Previewed(ui);
        await ui.Move(Key.Tab, "ConfirmBox");
        await ui.Press(Key.Space);

        static Task Wait(CancellationToken token) => Task.Delay(Timeout.Infinite, token);
        _exports.BeforeBatch = Wait;
        File.WriteAllText(ExportPath("out.csv"), "原有內容");
        _exportPicker.Next = new(ExportPath("out.csv"), true);
        await ui.Press(Key.Tab);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Export is { IsBusy: true, Progress.TotalRows: 4 });
        Assert.Equal("ExportHeading", TestWindow.Focused);
        ui.Capture($"005d-08-busy-{size}", scale);

        // Esc 不會離開，須明確取消。
        await ui.Press(Key.Escape);
        Assert.True(ui.Shell.IsExportOpen);
        await ui.Press(Key.Tab);
        Assert.Equal("CancelExportButton", TestWindow.Focused);
        await ui.Press(Key.Enter);
        await Until(() => !ui.Shell.Export!.IsBusy);
        Assert.Equal("ResultCard", TestWindow.Focused);
        Assert.Equal("原有內容", File.ReadAllText(ExportPath("out.csv")));
        ui.Capture($"005d-09-canceled-{size}", scale);

        // 目的檔被其他程式開啟時失敗，關閉後重試成功。
        _exports.BeforeBatch = null;
        using (File.Open(ExportPath("out.csv"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await ui.Press(Key.Tab);
            Assert.Equal("RetryExportButton", TestWindow.Focused);
            await ui.Press(Key.Enter);
            await Until(() => ui.Shell.Export is { HasResult: true, IsBusy: false });
            Assert.Contains("正由其他程式使用", ui.Find<TextBlock>("ResultText").Text);
            ui.Capture($"005d-10-in-use-{size}", scale);
        }

        await ui.Press(Key.Tab);
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Export is { Result.Title: "匯出完成", IsBusy: false });
        Assert.Equal(5, File.ReadAllLines(ExportPath("out.csv")).Length);

        // 匯出中直接關閉視窗。
        _exports.BeforeBatch = Wait;
        _exportPicker.Next = new(ExportPath("closing.csv"), false);
        ui.Shell.Export!.ExportCommand.Execute();
        await Until(() => ui.Shell.Export is { IsBusy: true, Progress.TotalRows: 4 });
        await Close(ui);
        Assert.False(File.Exists(ExportPath("closing.csv")));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));
    });
}
