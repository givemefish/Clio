using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Clio.Demo;
using Clio.Desktop.Demo;
using Clio.Presentation;

namespace Clio.Desktop.Tests;

public partial class MainWindowTests
{
    [Fact]
    public Task A1_shortcuts_and_drop_reach_preparation() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await TestWindow.Idle();
        Assert.Equal("EmptyOpenButton", TestWindow.Focused);
        ui.Capture("01-empty-1360x820");

        await ui.Press(Key.LeftCtrl, Key.O);
        Assert.Equal(1, ui.Picker.FileCalls);
        Assert.Equal(ShellPhase.Empty, ui.Shell.Phase);

        ui.Picker.Next = [DemoPath.Create(DemoScenario.Samples, folder: true)];
        await ui.Press(Key.LeftCtrl, Key.LeftShift, Key.O);
        Assert.Equal(1, ui.Picker.FolderCalls);
        Assert.Equal(ShellPhase.Prepared, ui.Shell.Phase);
        Assert.Equal("StartImportButton", TestWindow.Focused);
        ui.Capture("02-prepared-1360x820");

        ui.Shell.BackCommand.Execute();
        var drop = new DataObject(DataFormats.FileDrop, new[] { @"C:\logs\web01.log" });
        ui.Window.RaiseEvent(DropEvent(ui.Window, drop));
        await TestWindow.Idle();
        Assert.Equal(ShellPhase.Prepared, ui.Shell.Phase);

        // 只用鍵盤完成匯入。
        await ui.Press(Key.Enter);
        Assert.Equal(ShellPhase.Results, ui.Shell.Phase);
    });

    [Fact]
    public Task A2_slow_import_can_be_canceled_from_the_keyboard() => UiThread.Run(async () =>
    {
        var cleanup = new TaskCompletionSource();
        using var ui = new TestWindow(1360, 820, (_, token) =>
            token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : cleanup.Task);
        await ui.Import(DemoScenario.Slow);
        Assert.Equal("BusyHeading", TestWindow.Focused);
        Assert.False(ui.Find<Button>("OpenFilesButton").IsEnabled);
        ui.Capture("03-importing-1360x820");

        // 按住 Enter 開始匯入不會順帶取消。
        await ui.Press(Key.Enter);
        Assert.Equal(ShellPhase.Importing, ui.Shell.Phase);

        await ui.Press(Key.Tab);
        Assert.Equal("CancelImportButton", TestWindow.Focused);
        await ui.Press(Key.Enter);
        Assert.Equal(ShellPhase.Canceling, ui.Shell.Phase);
        Assert.False(ui.Find<Button>("CancelImportButton").IsEnabled);
        Assert.Equal("BusyHeading", TestWindow.Focused);
        ui.Capture("04-canceling-1360x820");

        cleanup.SetResult();
        await TestWindow.Idle();
        Assert.Equal(ShellPhase.Empty, ui.Shell.Phase);
        Assert.True(ui.Find<Button>("OpenFilesButton").IsEnabled);
    });

    [Fact]
    public Task A3_choosing_b_changes_counts_on_screen() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.Samples);
        Assert.Equal(("4", "3"), Counts(ui));
        Assert.Equal("全部來源", ui.Find<TextBlock>("ScopeText").Text);
        Assert.False(ui.Find<Border>("SourcePanel").IsVisible);

        ui.Find<Button>("SourceButton").Focus();
        await ui.Press(Key.Enter);
        Assert.True(ui.Find<Border>("SourcePanel").IsVisible);
        await ui.Press(Key.Tab);
        Assert.Equal("Tree:全部來源", TestWindow.Focused);

        // 取消 A.log 後只剩 B.log。
        await ui.Move(Key.Down, "Tree:A.log");
        await ui.Press(Key.Space);
        Assert.Equal(("1", "2"), Counts(ui));
        Assert.Equal("500", ((RequestRowViewModel)Assert.Single(ui.Find<ListView>("RequestList").Items)!).Status);
        ui.Capture("05-source-b-1360x820");

        // 取代工作階段後回到全部來源。
        await ui.Import(DemoScenario.Samples);
        Assert.Equal("全部來源", ui.Find<TextBlock>("ScopeText").Text);
        Assert.Equal(4, ui.Find<ListView>("RequestList").Items.Count);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task A4_rows_detail_and_tabs_work_from_the_keyboard(int width, int height) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(width, height);
        await ui.Import(DemoScenario.Samples);
        Assert.Equal((width, height), ((int)ui.Window.ActualWidth, (int)ui.Window.ActualHeight));
        var wide = width >= 1131;
        ui.Capture($"06-results-{width}x{height}");

        await ui.Press(Key.Down);
        if (TestWindow.Focused != "A.log:3")
        {
            await ui.Press(Key.Up);
        }

        Assert.Equal("A.log:3", TestWindow.Focused);
        await ui.Press(Key.Down);
        Assert.Equal("A.log:5", TestWindow.Focused);
        await ui.Press(Key.Enter);
        Assert.Equal(wide ? "A.log:5" : "CloseDetailButton", TestWindow.Focused);
        Assert.Equal(wide, ui.Find<Border>("ListPanel").IsVisible);
        Assert.True(ui.Find<Border>("DetailPanel").IsVisible);
        AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
        ui.Capture($"07-detail-{width}x{height}");
        ui.Capture($"07-detail-{width}x{height}-125pct", 1.25);

        if (wide)
        {
            await ui.Press(Key.Down);
            Assert.Equal("7", ui.Shell.Explorer!.Detail!.Row.Line);
            await ui.Press(Key.Up);
        }

        await ui.Press(Key.Escape);
        Assert.Null(ui.Shell.Explorer!.Detail);
        Assert.False(ui.Find<Border>("DetailPanel").IsVisible);
        Assert.Equal("A.log:5", TestWindow.Focused);

        // 清單往回一站是頁籤，左右鍵切換。
        await ui.Press(Key.LeftShift, Key.Tab);
        Assert.Equal("SelectedTab", TestWindow.Focused);
        await ui.Press(Key.Right);
        Assert.Equal(ExplorerTab.Issues, ui.Shell.Explorer.Tab);
        await ui.Press(Key.Tab);
        await ui.Press(Key.Down);
        await ui.Press(Key.Enter);
        Assert.IsType<IssueRowViewModel>(ui.Shell.Explorer.Detail!.Content);
        ui.Capture($"08-issue-{width}x{height}");
        await ui.Press(Key.Escape);
        Assert.Null(ui.Shell.Explorer.Detail);
        Assert.Contains(".log:", TestWindow.Focused);
    });

    [Theory]
    [InlineData(1360, 820)]
    [InlineData(1024, 700)]
    public Task A4_long_paths_never_cover_the_buttons(int width, int height) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(width, height, queries: demo => new LongPathQueries(demo));
        await ui.Import(DemoScenario.Samples);
        AssertInside(ui, ui.Find<Button>("NextButton"));
        AssertInside(ui, ui.Find<Button>("SourceButton"));

        await ui.Press(Key.Down);
        await ui.Press(Key.Enter);
        AssertInside(ui, ui.Find<Button>("CloseDetailButton"));
        Assert.Equal(0, ui.Find<ScrollViewer>("DetailScroll").ScrollableWidth);
        ui.Capture($"14-long-path-{width}x{height}");
    });

    [Fact]
    public Task Tab_order_follows_the_design() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.Paging);
        ui.Shell.Explorer!.NextPageCommand.Execute();
        await TestWindow.Idle();
        ui.Shell.Explorer.SelectedRequest = ui.Shell.Explorer.Requests[0];
        ui.Shell.Explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();
        ui.Find<Button>("OpenFilesButton").Focus();

        var order = new List<string> { TestWindow.Focused };
        for (var i = 0; i < 9; i++)
        {
            await ui.Press(Key.Tab);
            order.Add(TestWindow.Focused);
        }

        Assert.Equal(
            ["OpenFilesButton", "OpenFolderButton", "SourceButton", "SelectedTab", "Paging.log:202",
             "PreviousButton", "NextButton", "Splitter", "CloseDetailButton", "DetailScroll"],
            order);
    });

    [Fact]
    public Task Paging_keeps_focus_when_a_button_becomes_disabled() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1024, 700);
        await ui.Import(DemoScenario.Paging);
        ui.Find<Button>("NextButton").Focus();
        await ui.Press(Key.Enter);
        await ui.Press(Key.Enter);

        Assert.Equal("401–401 / 401 筆", ui.Find<TextBlock>("RangeText").Text);
        Assert.Equal("PreviousButton", TestWindow.Focused);
        ui.Capture("09-last-page-1024x700");
    });

    [Fact]
    public Task Narrow_detail_returns_to_the_same_row_and_scroll_position() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1024, 700);
        await ui.Import(DemoScenario.Paging);
        var list = ui.Find<ListView>("RequestList");
        list.SelectedIndex = 120;
        list.ScrollIntoView(list.SelectedItem);
        list.UpdateLayout();
        ((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(120)).Focus();
        var scroll = FindScroll(list)!;
        var offset = scroll.VerticalOffset;
        Assert.True(offset > 0);

        await ui.Press(Key.Enter);
        Assert.Equal("CloseDetailButton", TestWindow.Focused);
        await ui.Press(Key.Enter);

        Assert.Equal("Paging.log:122", TestWindow.Focused);
        Assert.Equal(offset, scroll.VerticalOffset);
    });

    [Fact]
    public Task Resizing_moves_between_side_by_side_and_covering_detail() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.Samples);
        await ui.Press(Key.Down);
        await ui.Press(Key.Enter);
        Assert.Equal(340, ui.Find<Border>("DetailPanel").ActualWidth, 1.0);

        ui.Window.Width = 1024;
        await TestWindow.Idle();
        Assert.False(ui.Find<Border>("ListPanel").IsVisible);
        Assert.Equal("CloseDetailButton", TestWindow.Focused);

        ui.Window.Width = 1360;
        await TestWindow.Idle();
        Assert.True(ui.Find<Border>("ListPanel").IsVisible);
        Assert.Equal(340, ui.Find<Border>("DetailPanel").ActualWidth, 1.0);
    });

    [Theory]
    [InlineData(1360, 1140, 20, 740)]
    [InlineData(1600, 1360, 32, 980)]
    public Task R1_widened_detail_stays_usable_after_the_window_shrinks(
        int before, int after, int steps, int widened) => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(before, 820);
        var detail = ui.Find<Border>("DetailPanel");
        var close = ui.Find<Button>("CloseDetailButton");
        await OpenWidenedDetail(ui, steps);
        Assert.Equal(widened, detail.ActualWidth, 1.0);
        ui.Capture($"15-widened-{before}x820");

        ui.Window.Width = after;
        await TestWindow.Idle();
        Assert.True(ui.Find<Border>("ListPanel").IsVisible);
        Assert.InRange(ui.Find<Border>("ListPanel").ActualWidth, 479, 481);
        AssertInside(ui, close);
        AssertInside(ui, detail);
        ui.Capture($"16-widened-{before}-to-{after}x820");

        await ui.Click(close);
        Assert.Null(ui.Shell.Explorer!.Detail);
        Assert.Equal("3", ui.Shell.Explorer.SelectedRequest!.Line);
        Assert.Equal("A.log:3", TestWindow.Focused);

        // 重新開啟後仍受限，Esc 也回到原列。
        await ui.Press(Key.Enter);
        AssertInside(ui, close);
        await ui.Press(Key.Escape);
        Assert.Null(ui.Shell.Explorer.Detail);
        Assert.Equal("A.log:3", TestWindow.Focused);

        // 空間恢復時還原使用者調整的寬度。
        await ui.Press(Key.Enter);
        ui.Window.Width = before;
        await TestWindow.Idle();
        Assert.Equal(widened, detail.ActualWidth, 1.0);
    });

    [Fact]
    public Task R1_widened_detail_survives_the_covering_layout() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        var detail = ui.Find<Border>("DetailPanel");
        var close = ui.Find<Button>("CloseDetailButton");
        await OpenWidenedDetail(ui, 20);

        ui.Window.Width = 1024;
        await TestWindow.Idle();
        Assert.False(ui.Find<Border>("ListPanel").IsVisible);
        Assert.Equal("CloseDetailButton", TestWindow.Focused);
        AssertInside(ui, close);
        await ui.Click(close);
        Assert.Equal("A.log:3", TestWindow.Focused);
        await ui.Press(Key.Enter);
        AssertInside(ui, close);

        ui.Window.Width = 1140;
        await TestWindow.Idle();
        Assert.True(ui.Find<Border>("ListPanel").IsVisible);
        AssertInside(ui, close);

        ui.Window.Width = 1360;
        await TestWindow.Idle();
        Assert.Equal(740, detail.ActualWidth, 1.0);
    });

    private static async Task OpenWidenedDetail(TestWindow ui, int steps)
    {
        await ui.Import(DemoScenario.Samples);
        ui.Shell.Explorer!.SelectedRequest = ui.Shell.Explorer.Requests[0];
        ui.Shell.Explorer.OpenDetailCommand.Execute();
        await TestWindow.Idle();
        ui.Find<GridSplitter>("Splitter").Focus();
        for (var i = 0; i < steps; i++)
        {
            await ui.Press(Key.Left);
        }
    }

    [Fact]
    public Task A5_failure_empty_and_issue_only_screens() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.Samples);

        await ui.Import(DemoScenario.Failure);
        Assert.True(ui.Find<Border>("NoticeBar").IsVisible);
        Assert.Equal(4, ui.Find<ListView>("RequestList").Items.Count);
        ui.Capture("10-failure-keeps-results-1360x820");

        await ui.Import(DemoScenario.Empty);
        Assert.False(ui.Find<Border>("NoticeBar").IsVisible);
        Assert.False(ui.Find<DockPanel>("Results").IsVisible);
        Assert.Equal("ReopenButton", TestWindow.Focused);
        ui.Capture("11-no-rows-1360x820");

        await ui.Import(DemoScenario.IssuesOnly);
        Assert.Equal(1, ui.Find<TabControl>("Tabs").SelectedIndex);
        Assert.Equal(2, ui.Find<ListView>("IssueList").Items.Count);
        ui.Capture("12-issues-only-1360x820");
    });

    [Fact]
    public Task Only_visible_rows_are_realized() => UiThread.Run(async () =>
    {
        using var ui = new TestWindow(1360, 820);
        await ui.Import(DemoScenario.Paging);
        var list = ui.Find<ListView>("RequestList");

        var realized = Enumerable.Range(0, list.Items.Count).Count(i => list.ItemContainerGenerator.ContainerFromIndex(i) is not null);

        Assert.Equal(200, list.Items.Count);
        Assert.InRange(realized, 1, 60);
    });

    [Fact]
    public Task High_contrast_palette_replaces_every_color() => UiThread.Run(async () =>
    {
        var dictionaries = System.Windows.Application.Current.Resources.MergedDictionaries;
        var normal = dictionaries[0];
        var highContrast = new ResourceDictionary { Source = new Uri("/Clio;component/Themes/HighContrast.xaml", UriKind.Relative) };
        Assert.Equal(normal.Keys.Cast<string>().Order(), highContrast.Keys.Cast<string>().Order());

        dictionaries[0] = highContrast;
        try
        {
            using var ui = new TestWindow(1360, 820);
            await ui.Import(DemoScenario.Samples);
            await ui.Press(Key.Down);
            await ui.Press(Key.Enter);
            Assert.Equal(SystemColors.WindowColor, ((SolidColorBrush)ui.Window.Background).Color);
            ui.Capture("13-system-colors-1360x820");
        }
        finally
        {
            dictionaries[0] = normal;
        }
    });

    [Fact]
    public Task Demo_picker_offers_every_scenario() => UiThread.Run(async () =>
    {
        var dialog = new DemoPickerWindow(folder: false);
        dialog.Show();
        await TestWindow.Idle();
        var list = (ListBox)dialog.FindName("Scenarios");

        Assert.Equal(Enum.GetValues<DemoScenario>().Length, list.Items.Count);
        Assert.Equal(DemoScenario.Samples, dialog.Scenario);
        Assert.Contains("示範資料", dialog.Title);
        dialog.Close();
    });

    private static (string, string) Counts(TestWindow ui) =>
        (ui.Find<TextBlock>("RequestCountText").Text, ui.Find<TextBlock>("IssueCountText").Text);

    private static void AssertInside(TestWindow ui, FrameworkElement element)
    {
        var content = (FrameworkElement)ui.Window.Content;
        var bounds = element.TransformToAncestor(content).TransformBounds(new Rect(element.RenderSize));
        Assert.True(new Rect(content.RenderSize).Contains(bounds), $"{element.Name} 超出視窗");
    }

    private static ScrollViewer? FindScroll(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if ((child as ScrollViewer ?? FindScroll(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // DragEventArgs 沒有公開的建構式。
    private static DragEventArgs DropEvent(DependencyObject target, IDataObject data)
    {
        var constructor = typeof(DragEventArgs).GetConstructors(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Single();
        var args = (DragEventArgs)constructor.Invoke([data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point()]);
        args.RoutedEvent = DragDrop.DropEvent;
        return args;
    }
}
