using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Clio.Application;
using Clio.GeoIp;
using Clio.Import;
using Clio.Import.Tests;
using Clio.Presentation;
using Clio.Storage;

namespace Clio.Desktop.Tests;

/// <summary>004E：以系統鍵盤操作來源設定，再由實際匯入的明細核對來源資訊。</summary>
public sealed partial class RealImportTests
{
    private readonly FakeGeoPicker _geoPicker = new();

    private string ProxyPath => Path.Combine(_root, "proxy.json");

    private TestWindow OpenWithSources(double width, double height) => new(width, height, picker =>
    {
        var rules = new JsonSourceRuleStore(RulesPath);
        var store = new DuckDbSessionStore(Sessions);
        return new(picker, new SourcePreparer(rules), new ImportService(store, rules), store, TimeZoneInfo.Utc, store, rules, store,
            new JsonProxySettingsStore(ProxyPath),
            new(new MmdbLocator(), new JsonGeoSettingsStore(Path.Combine(_root, "geoip.json")), _geoPicker));
    });

    private static async Task Type(TestWindow ui, string text)
    {
        foreach (var c in text)
        {
            await ui.Press(c switch { '.' => Key.OemPeriod, '/' => Key.Oem2, _ => Key.D0 + (c - '0') });
        }
    }

    private static string Source(TestWindow ui, string name) =>
        ((RequestDetailContent)ui.Shell.Explorer!.Detail!.Content!).Source.Single(f => f.Name == name).Value;

    /// <summary>把明細捲到來源區塊並截圖。</summary>
    private static async Task CaptureSource(TestWindow ui, string name, double scale)
    {
        var title = Walk(ui.Find<Border>("DetailPanel")).OfType<TextBlock>().Single(t => t.Text == "來源與裝置 · 推估");
        var scroll = ui.Find<ScrollViewer>("DetailScroll");
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + title.TransformToAncestor(scroll).Transform(default).Y - 20);
        await TestWindow.Idle();
        ui.Capture(name, scale);
    }

    /// <summary>可見的按鈕與輸入欄都沒有超出設定頁的左右兩側。</summary>
    private static void AssertInside(TestWindow ui)
    {
        var page = ui.Find<SettingsView>("SettingsPage");
        foreach (var control in Walk(page).OfType<Control>().Where(c => c is Button or TextBox && c.IsVisible))
        {
            var bounds = control.TransformToAncestor(page).TransformBounds(new Rect(control.RenderSize));
            Assert.True(bounds.Left >= 0 && bounds.Right <= page.ActualWidth, $"{control.Name} {bounds}");
        }
    }

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task S_E1_E3_sources_are_configured_and_traced_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        var log = Write("source.log", SourceSamples.Log);
        var database = Path.Combine(_root, "geo.mmdb");
        await File.WriteAllBytesAsync(database, SourceSamples.Database());
        var ui = OpenWithSources(width, height);
        var scale = GetDpiForWindow(new WindowInteropHelper(ui.Window).Handle) / 96d;
        var size = $"{width}x{height}";
        await MoveBack(ui, "SettingsButton");
        await ui.Press(Key.Enter);
        Assert.Equal("CloseSettingsButton", TestWindow.Focused);
        Assert.False(ui.Find<Button>("EmptyOpenButton").IsVisible);
        var proxy = ui.Shell.Settings.Proxy!;
        await Until(() => proxy.CanEdit);

        // 無效時說明原因並保留輸入，補完後再按 Enter。
        await ui.Move(Key.Tab, "新增可信網段");
        InputMethod.SetIsInputMethodEnabled((TextBox)Keyboard.FocusedElement, false);
        await Type(ui, "10.0.0.1");
        await ui.Press(Key.Enter);
        Assert.True(ui.Find<TextBlock>("NetworkErrorText").IsVisible);
        ui.Capture($"004e-01-invalid-{size}", scale);
        await ui.Press(Key.Back);
        await Type(ui, "0/8");
        await ui.Press(Key.Enter);
        await Until(() => proxy.Networks.Count == 1);
        Assert.Equal(("新增可信網段", ""), (TestWindow.Focused, ui.Find<TextBox>("NetworkBox").Text));
        Assert.False(ui.Find<TextBlock>("NetworkErrorText").IsVisible);
        await ui.Move(Key.Tab, "新增轉送欄位");
        proxy.FieldInput = "X-Forwarded-For";
        await ui.Move(Key.Tab, "AddFieldButton");
        await ui.Press(Key.Space);
        await Until(() => proxy.Fields.Count == 1);
        Assert.Equal("新增轉送欄位", TestWindow.Focused);

        _geoPicker.Next = database;
        await ui.Move(Key.Tab, "ChooseGeoButton");
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Settings.Geo is { Database: not null, IsOpening: false });
        await TestWindow.Idle();
        Assert.Equal("ChooseGeoButton", TestWindow.Focused);
        AssertInside(ui);
        Assert.Equal(0, ui.Find<ScrollViewer>("SettingsScroll").ScrollableWidth);
        var tree = AccessibilityTests.Tree(ui);
        AccessibilityTests.AssertReadable(tree);
        foreach (var name in new[] { "移除 10.0.0.0/8", "移除 X-Forwarded-For", "資料庫：GeoLite2-City", "建置日期：2026-12-01" })
        {
            Assert.Contains(tree, p => p.GetName() == name);
        }

        Assert.DoesNotContain(tree, p => p.GetAutomationId() == "EmptyOpenButton" && p.IsControlElement());
        ui.Capture($"004e-02-database-{size}", scale);
        ui.Find<ScrollViewer>("SettingsScroll").ScrollToTop();
        await TestWindow.Idle();
        ui.Capture($"004e-03-settings-{size}", scale);

        // 設定開啟期間不能開檔。
        await ui.Press(Key.LeftCtrl, Key.O);
        Assert.Equal(0, ui.Picker.FileCalls);
        await ui.Press(Key.Escape);
        Assert.Equal("SettingsButton", TestWindow.Focused);

        await Pick(ui, log);
        await ui.Press(Key.Enter);
        await Imported(ui);
        await OpenRow(ui, "source.log:2");
        var panel = ui.Find<Border>("DetailPanel");
        var text = ScreenText(panel);
        foreach (var expected in new[] { "10.0.0.2", "1.2.3.4", "Chrome", "Windows", "https://ref.example:8443", "Country A（AA），Region A", "GeoLite2-City，2026-12-01", "第 2 行" })
        {
            Assert.Contains(expected, text);
        }

        Assert.Contains(text, t => t.Contains("GeoLite Data created by MaxMind"));
        Assert.DoesNotContain(text, t => t.Contains(SampleLogs.Secret));
        Assert.Equal(0, ui.Find<ScrollViewer>("DetailScroll").ScrollableWidth);
        await CaptureSource(ui, $"004e-04-proxied-{size}", scale);

        await ui.Press(Key.Escape);
        await OpenRow(ui, "source.log:3");
        Assert.Equal(("198.51.100.9", "保留網段，沒有查詢"), (Source(ui, "推估來源"), Source(ui, "位置")));
        await CaptureSource(ui, $"004e-05-forged-{size}", scale);
        await ui.Press(Key.Escape);
        await OpenRow(ui, "source.log:4");
        Assert.Equal(("未知", "無法辨識"), (Source(ui, "推估來源"), Source(ui, "瀏覽器")));
        Assert.DoesNotContain(ScreenText(panel), t => t.Contains(SampleLogs.Secret));
        await CaptureSource(ui, $"004e-06-unknown-{size}", scale);

        // 沒有可複製的內容。
        ui.Find<ScrollViewer>("DetailScroll").Focus();
        var clipboard = GetClipboardSequenceNumber();
        await ui.Press(Key.LeftCtrl, Key.A);
        await ui.Press(Key.LeftCtrl, Key.C);
        AssertNotCopied(clipboard);

        // 移除網段並停用資料庫。明細立即改變位置，推估來源不變並提示重新匯入。
        ui.Find<Button>("SettingsButton").Focus();
        await ui.Press(Key.Enter);
        await Until(() => proxy.CanEdit);
        var remove = Walk(ui.Find<ItemsControl>("NetworkItems")).OfType<Button>().Single();
        remove.Focus();
        await ui.Press(Key.Enter);
        await Until(() => proxy.Networks.Count == 0);
        Assert.Equal("新增可信網段", TestWindow.Focused);
        Assert.True(ui.Find<TextBlock>("OutdatedText").IsVisible);
        await ui.Move(Key.Tab, "DisableGeoButton");
        await ui.Press(Key.Enter);
        await Until(() => ui.Shell.Settings.Geo is { Database: null } geo && geo.ChooseCommand.CanExecute());
        await TestWindow.Idle();
        Assert.Equal("ChooseGeoButton", TestWindow.Focused);
        ui.Capture($"004e-07-disabled-{size}", scale);
        await ui.Press(Key.Escape);
        Assert.Equal("SettingsButton", TestWindow.Focused);
        Assert.Equal("可信代理設定已變更", ui.Shell.Notice!.Title);
        Assert.Equal(("未知", "未啟用地理資料庫"), (Source(ui, "推估來源"), Source(ui, "位置")));
        Assert.Contains("代理設定已變更，這裡仍採用匯入時的設定。重新匯入後才會套用。", ScreenText(panel));
        await CaptureSource(ui, $"004e-08-outdated-{size}", scale);

        await Close(ui);
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));
        Assert.False(File.Exists(Path.Combine(_root, "geoip.json")));
        File.Move(database, database + ".moved");
    });
}
