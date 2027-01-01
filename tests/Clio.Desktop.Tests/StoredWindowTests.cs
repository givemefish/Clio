using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clio.Presentation;
using Clio.Storage.Tests;
using StoredSamples = Clio.Presentation.Tests.StoredSamples;

namespace Clio.Desktop.Tests;

/// <summary>002D 的畫面操作，資料來自真實的暫存 DuckDB。</summary>
public partial class MainWindowTests
{
    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task D1_D5_paging_from_the_keyboard_builds_only_visible_rows(int width, int height) => UiThread.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        using var ui = Stored(width, height, samples);
        await ImportStored(ui);
        var list = ui.Find<ListView>("RequestList");
        Assert.Equal("1–200 / 401 筆", ui.Find<TextBlock>("RangeText").Text);
        Assert.Equal(200, list.Items.Count);
        Assert.InRange(Realized(list), 1, 60);
        Assert.False(ui.Find<Button>("PreviousButton").IsEnabled);
        ui.Capture($"002d-01-page-1-{width}x{height}");

        list.ScrollIntoView(list.Items[150]);
        await TestWindow.Idle();
        Assert.True(FindScroll(list)!.VerticalOffset > 0);
        ui.Find<Button>("NextButton").Focus();
        await ui.Press(Key.Enter);
        await Loaded(ui);
        Assert.Equal("201–400 / 401 筆", ui.Find<TextBlock>("RangeText").Text);
        Assert.Equal(0, FindScroll(list)!.VerticalOffset);
        Assert.Equal("NextButton", TestWindow.Focused);
        ui.Capture($"002d-02-page-2-{width}x{height}");

        await ui.Press(Key.Enter);
        await Loaded(ui);
        Assert.Equal("/item/401", ((RequestRowViewModel)Assert.Single(list.Items)!).Path);
        Assert.Equal("PreviousButton", TestWindow.Focused);
        AssertInside(ui, ui.Find<Button>("PreviousButton"));
        ui.Capture($"002d-03-page-3-{width}x{height}");
        Assert.Empty(samples.DetailQueries);

        // 用滑鼠往回翻，同樣從第一列開始。
        await ui.Click(ui.Find<Button>("PreviousButton"));
        await Loaded(ui);
        list.ScrollIntoView(list.Items[150]);
        await TestWindow.Idle();
        Assert.True(FindScroll(list)!.VerticalOffset > 0);
        await ui.Click(ui.Find<Button>("PreviousButton"));
        await Loaded(ui);
        Assert.Equal(("1–200 / 401 筆", 0d), (ui.Find<TextBlock>("RangeText").Text, FindScroll(list)!.VerticalOffset));
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    [InlineData(560, 480)]
    public Task D4_D7_time_zone_keeps_page_row_and_scroll(int width, int height) => UiThread.Run(async () =>
    {
        var start = new DateTimeOffset(2026, 8, 1, 15, 0, 0, TimeSpan.Zero);
        var file = SampleData.File(1, "day.log", Application.SourceAttribution.Unknown,
            [
                .. Enumerable.Range(0, 250).Select(i =>
                    SampleData.Request(1, i + 2, start.AddMinutes(i), "GET", $"/item/{i}", 200, i % 2 == 0 ? 0 : null)),
                SampleData.Request(1, 300, null, "GET", "/no-time", 200, 5),
            ], []);
        await using var samples = new StoredSamples(file);
        using var ui = Stored(width, height, samples);
        await ImportStored(ui);
        ui.Find<Button>("NextButton").Focus();
        await ui.Press(Key.Enter);
        await Loaded(ui);

        var explorer = ui.Shell.Explorer!;
        var list = ui.Find<ListView>("RequestList");
        list.SelectedIndex = 40;
        list.ScrollIntoView(list.Items[49]);
        await TestWindow.Idle();
        list.ScrollIntoView(list.Items[40]);
        await TestWindow.Idle();
        var (row, offset, queries) = (explorer.SelectedRequest!, FindScroll(list)!.VerticalOffset, samples.RequestQueries.Count);
        Assert.True(offset > 0);
        Assert.Equal("2026-08-02 03:00:00", row.Time);
        Assert.Equal("未記錄", explorer.Requests[^1].Time);
        ui.Capture($"002d-04-local-{width}x{height}");

        var box = ui.Find<ComboBox>("TimeZoneBox");
        AssertInside(ui, box);
        ui.Find<Button>("SourceButton").Focus();
        await ui.Press(Key.Tab);
        Assert.Equal("TimeZoneBox", TestWindow.Focused);
        await ui.Press(Key.Down);
        Assert.Equal("UTC", box.SelectedItem);
        Assert.Equal("2026-08-01 19:00:00", row.Time);
        Assert.Contains(Texts(list), t => t == "2026-08-01 19:00:00");
        Assert.DoesNotContain(Texts(list), t => t == "2026-08-02 03:00:00");
        Assert.Equal((row, 2, offset, queries),
            (explorer.SelectedRequest!, explorer.PageNumber, FindScroll(list)!.VerticalOffset, samples.RequestQueries.Count));
        ui.Capture($"002d-05-utc-{width}x{height}");

        await ui.Press(Key.Up);
        Assert.Equal("2026-08-02 03:00:00", row.Time);

        // 滑鼠展開選單後以鍵盤選擇，Esc 只關閉選單。
        await ui.Click(box);
        Assert.True(box.IsDropDownOpen);
        await ui.Press(Key.Down);
        await ui.Press(Key.Enter);
        Assert.Equal((false, "2026-08-01 19:00:00"), (box.IsDropDownOpen, row.Time));
        await ui.Click(box);
        await ui.Press(Key.Escape);
        Assert.False(box.IsDropDownOpen);
    });

    [Fact]
    public Task D3_failed_page_is_retried_from_the_keyboard() => UiThread.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        using var ui = Stored(1360, 820, samples);
        await ImportStored(ui);
        samples.BeforeReply = _ => throw new IOException();
        ui.Find<Button>("NextButton").Focus();
        await ui.Press(Key.Enter);
        await Loaded(ui);
        Assert.True(ui.Shell.Explorer!.LoadFailed);
        ui.Capture("002d-06-retry-1360x820");

        var gate = new TaskCompletionSource();
        samples.BeforeReply = _ => gate.Task;
        ui.Find<Button>("RetryPageButton").Focus();
        await ui.Press(Key.Enter);
        Assert.Equal("RequestList", TestWindow.Focused);
        gate.SetResult();
        await Loaded(ui);
        Assert.Equal(("/item/201", 1), (ui.Shell.Explorer.Requests[0].Path, samples.Imports));
        await ui.Press(Key.Down);
        Assert.StartsWith("Paging.log:", TestWindow.Focused);
    });

    [Fact]
    public Task D6_late_replies_never_refill_an_empty_selection() => UiThread.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.M());
        using var ui = Stored(1360, 820, samples);
        await ImportStored(ui);
        Assert.Equal(("18", "4"), Counts(ui));
        var explorer = ui.Shell.Explorer!;
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();

        var gate = new TaskCompletionSource();
        samples.BeforeReply = _ => gate.Task;
        var root = explorer.Selection.Root;
        root.Children[1].ToggleCommand.Execute();
        root.Children[2].ToggleCommand.Execute();
        root.Children[0].Children.Single(h => h.Name == "WEB02").ToggleCommand.Execute();
        await TestWindow.Idle();
        Assert.Equal(("12", "2"), Counts(ui));
        root.ToggleCommand.Execute();
        root.ToggleCommand.Execute();
        gate.SetResult();
        await Task.Delay(200);
        await TestWindow.Idle();

        Assert.Equal(("0", "0"), Counts(ui));
        Assert.Empty(ui.Find<ListView>("RequestList").Items);
        Assert.False(ui.Find<Border>("DetailPanel").IsVisible);
        ui.Capture("002d-07-empty-selection-1360x820");

        samples.BeforeReply = null;
        ui.Find<Button>("ClearFilterButton").Focus();
        await ui.Press(Key.Enter);
        await Loaded(ui);
        Assert.Equal((("18", "4"), 1), (Counts(ui), samples.Imports));
        ui.Capture("002d-08-all-sources-1360x820");
    });

    [Fact]
    public Task Column_headers_never_sort_the_page() => UiThread.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.M());
        using var ui = Stored(1360, 820, samples);
        await ImportStored(ui);
        var list = ui.Find<ListView>("RequestList");
        var before = list.Items.Cast<RequestRowViewModel>().ToList();
        var headers = Descendants(list).OfType<GridViewColumnHeader>().Where(h => h.Column is not null).ToList();
        Assert.Equal(7, headers.Count);
        foreach (var header in headers)
        {
            await ui.Click(header);
        }

        Assert.Equal(before, list.Items.Cast<RequestRowViewModel>());
        Assert.Empty(list.Items.SortDescriptions);
        Assert.Single(samples.RequestQueries);
    });

    private static TestWindow Stored(double width, double height, StoredSamples samples) => new(width, height, picker =>
    {
        picker.Next = ["stored"];
        return new(picker, samples, samples, samples, TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8"));
    });

    private static async Task ImportStored(TestWindow ui)
    {
        ui.Shell.OpenFilesCommand.Execute();
        await TestWindow.Idle();
        ui.Shell.StartImportCommand.Execute();
        await Until(() => ui.Shell.Phase == ShellPhase.Results);
        await Loaded(ui);
    }

    private static async Task Loaded(TestWindow ui)
    {
        await Until(() => !ui.Shell.Explorer!.IsLoading);
        await TestWindow.Idle();
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "等候逾時。");
            await Task.Delay(5);
        }
    }

    private static int Realized(ListView list) => Descendants(list).OfType<ListViewItem>().Count();

    private static IEnumerable<string> Texts(ListView list) => Descendants(list).OfType<TextBlock>().Select(t => t.Text);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }
}
