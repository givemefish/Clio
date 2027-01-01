using System.Collections.Concurrent;
using System.Diagnostics;
using Clio.Application;
using Clio.Storage.Tests;

namespace Clio.Presentation.Tests;

/// <summary>002D 的驗收情境，以真實 DuckDB 查詢並在單一執行緒上更新畫面狀態。</summary>
public class StoredExplorerTests
{
    private static readonly string[] AllRequestsM =
        ["1:5", "4:5", "5:5", "6:5", "4:6", "1:6", "5:7", "3:4", "2:5", "5:8", "6:6", "1:7", "2:6", "5:9", "4:8", "3:5", "1:9", "7:3"];

    [Fact]
    public Task D1_pages_cover_every_row_once() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        var explorer = await Import(samples);
        var seen = new List<string>();
        var sizes = new List<int>();
        var ranges = new List<string>();
        while (true)
        {
            sizes.Add(explorer.Requests.Count);
            ranges.Add(explorer.RangeText);
            seen.AddRange(explorer.Requests.Select(r => r.Path));
            if (!explorer.NextPageCommand.CanExecute())
            {
                break;
            }

            explorer.NextPageCommand.Execute();
            await Loaded(explorer);
        }

        Assert.Equal([200, 200, 1], sizes);
        Assert.Equal(["1–200 / 401 筆", "201–400 / 401 筆", "401–401 / 401 筆"], ranges);
        Assert.Equal(Enumerable.Range(1, 401).Select(n => $"/item/{n}"), seen);
        Assert.Equal(("/item/401", "402"), (explorer.Requests[0].Path, explorer.Requests[0].Line));

        explorer.PreviousPageCommand.Execute();
        await Loaded(explorer);
        Assert.Equal(("/item/201", "/item/400"), (explorer.Requests[0].Path, explorer.Requests[^1].Path));
    });

    [Fact]
    public Task D2_sources_and_tabs_change_counts_and_drop_the_old_selection() => Ui.Run(async () =>
    {
        var clean = SampleData.Paging()[0];
        clean = clean with
        {
            Source = clean.Source with { Id = 3, Order = 2 },
            Requests = [.. clean.Requests.Select(r => r with { Summary = r.Summary with { Key = r.Summary.Key with { SourceId = 3 } } })],
        };
        await using var samples = new StoredSamples([.. SampleData.AB(), clean]);
        var explorer = await Import(samples);
        explorer.NextPageCommand.Execute();
        await Loaded(explorer);
        await Open(explorer, explorer.Requests[0]);

        explorer.SelectOnly(explorer.File("B.log"));
        await Loaded(explorer);
        Assert.Equal((1, 2, 1), (explorer.RequestCount, explorer.IssueCount, explorer.PageNumber));
        Assert.Null(explorer.SelectedRequest);
        Assert.Null(explorer.Detail);
        Assert.Equal("500", Assert.Single(explorer.Requests).Status);

        explorer.Tab = ExplorerTab.Issues;
        await Loaded(explorer);
        Assert.Equal(["1", "3"], explorer.Issues.Select(i => i.Line));

        explorer.SelectOnly(explorer.File("Paging.log"));
        await Loaded(explorer);
        Assert.Equal(("0 筆", "0 / 0"), (explorer.RangeText, explorer.PageText));
        Assert.True(explorer.IsPageEmpty);
        Assert.False(explorer.NextPageCommand.CanExecute());
        Assert.False(explorer.PreviousPageCommand.CanExecute());
    });

    [Theory]
    [InlineData(ExplorerTab.Requests)]
    [InlineData(ExplorerTab.Issues)]
    public Task D3_the_last_choice_wins_when_earlier_replies_arrive_last(ExplorerTab tab) => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.AB());
        var explorer = await Import(samples);
        explorer.Tab = tab;
        await Loaded(explorer);

        var replies = new List<(SourceScope Sources, TaskCompletionSource Gate)>();
        samples.BeforeReply = query =>
        {
            replies.Add((query.Sources, new()));
            return replies[^1].Gate.Task;
        };
        explorer.File("B.log").ToggleCommand.Execute();
        await Until(() => replies.Count == 1);
        explorer.SelectOnly(explorer.File("B.log"));
        explorer.Selection.ClearFilterCommand.Execute();
        // 中途清空來源時不查詢，其餘每次切換各查詢一次。
        await Until(() => replies.Count == 4);
        Assert.Equal(1, replies.Count(r => r.Sources.Equals(SourceScope.Of([1]))));

        var current = replies.FindLastIndex(r => r.Sources.IsAll);
        var late = replies.Where((_, i) => i != current).ToList();
        replies[current].Gate.SetResult();
        await Settle();
        foreach (var (_, gate) in late)
        {
            gate.SetResult();
            await Settle();
        }

        Assert.Equal((4, 3), (explorer.RequestCount, explorer.IssueCount));
        Assert.Equal(tab == ExplorerTab.Requests ? 4 : 3, Math.Max(explorer.Requests.Count, explorer.Issues.Count));
        Assert.False(explorer.IsLoading);
    });

    [Fact]
    public Task D3_D7_retry_reads_only_the_current_page_and_sources() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples([.. SampleData.Paging(), SampleData.AB()[1]]);
        var explorer = await Import(samples);
        explorer.SelectOnly(explorer.File("Paging.log"));
        explorer.TimeZone.SelectedIndex = 1;
        await Loaded(explorer);
        samples.BeforeReply = _ => throw new IOException("SECRET");
        explorer.NextPageCommand.Execute();
        await Loaded(explorer);
        Assert.True(explorer.LoadFailed);
        Assert.Empty(explorer.Requests);

        samples.BeforeReply = null;
        var before = samples.RequestQueries.Count;
        explorer.RetryPageCommand.Execute();
        await Loaded(explorer);

        var retry = Assert.Single(samples.RequestQueries.Skip(before));
        Assert.Equal((SourceScope.Of([1]), 2), (retry.Sources, retry.PageNumber));
        Assert.Equal("/item/201", explorer.Requests[0].Path);
        Assert.Equal((1, 1), (samples.Imports, explorer.TimeZone.SelectedIndex));
    });

    [Fact]
    public Task D4_time_zone_changes_only_the_displayed_time() => Ui.Run(async () =>
    {
        var file = SampleData.File(1, "day.log", SourceAttribution.Unknown,
            [
                SampleData.Request(1, 2, new(2026, 8, 1, 20, 0, 0, TimeSpan.Zero), "GET", "/zero", 200, 0),
                SampleData.Request(1, 3, null, "GET", "/missing", 200, null),
            ], []);
        await using var samples = new StoredSamples(file);
        var explorer = await Import(samples);
        Assert.Equal(["本機 · UTC+8", "UTC"], explorer.TimeZone.Options);
        Assert.Equal(["2026-08-02 04:00:00", "未記錄"], explorer.Requests.Select(r => r.Time));
        Assert.Equal(["0", "未記錄"], explorer.Requests.Select(r => r.Duration));

        await Open(explorer, explorer.Requests[0]);
        var row = explorer.SelectedRequest!;
        var queries = (samples.RequestQueries.Count, samples.DetailQueries.Count);
        var notified = new List<string?>();
        row.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        explorer.TimeZone.SelectedIndex = 1;
        Assert.Equal(["2026-08-01 20:00:00", "未記錄"], explorer.Requests.Select(r => r.Time));
        Assert.Contains("2026-08-01 20:00:00", row.AccessibleName);
        Assert.Equal([nameof(row.Time), nameof(row.AccessibleName)], notified);
        Assert.Contains(new FieldLine("時間", "2026-08-01 20:00:00 UTC+00:00"), Content(explorer).Facts);
        Assert.Same(row, explorer.SelectedRequest);

        explorer.TimeZone.SelectedIndex = 0;
        Assert.Equal("2026-08-02 04:00:00", row.Time);
        Assert.Contains(new FieldLine("時間", "2026-08-02 04:00:00 UTC+08:00"), Content(explorer).Facts);
        Assert.Equal(queries, (samples.RequestQueries.Count, samples.DetailQueries.Count));
    });

    [Fact]
    public Task D4_daylight_saving_is_resolved_for_each_row() => Ui.Run(async () =>
    {
        // 三月最後一個星期日 01:00 UTC 起加一小時，十月最後一個星期日 01:00 UTC 止。
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone("DST", TimeSpan.FromHours(1), "DST", "DST", "DST", [rule]);
        var file = SampleData.File(1, "dst.log", SourceAttribution.Unknown,
            [
                SampleData.Request(1, 2, new(2026, 3, 29, 0, 59, 59, TimeSpan.Zero), null, "/before", 200, 1),
                SampleData.Request(1, 3, new(2026, 3, 29, 1, 0, 0, TimeSpan.Zero), null, "/after", 200, 1),
            ], []);
        await using var samples = new StoredSamples(file);
        var explorer = await Import(samples, zone);

        Assert.Equal("本機時區", explorer.TimeZone.Options[0]);
        Assert.Equal(["2026-03-29 01:59:59", "2026-03-29 03:00:00"], explorer.Requests.Select(r => r.Time));
    });

    [Fact]
    public Task D5_only_the_current_page_is_read_and_built() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        var explorer = await Import(samples);
        explorer.NextPageCommand.Execute();
        await Loaded(explorer);

        Assert.Equal([(1, 200), (2, 200)], samples.RequestQueries.Select(q => (q.PageNumber, q.PageSize)));
        Assert.Equal(200, explorer.Requests.Count);
        Assert.Empty(samples.DetailQueries);
        Assert.Empty(samples.IssueQueries);

        await Open(explorer, explorer.Requests[3]);
        Assert.Equal(205, Assert.Single(samples.DetailQueries).LineNumber);
    });

    [Theory]
    [InlineData(ExplorerTab.Requests)]
    [InlineData(ExplorerTab.Issues)]
    public Task D6_an_empty_selection_stays_empty_after_late_replies(ExplorerTab tab) => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.M());
        var explorer = await Import(samples);
        await Open(explorer, explorer.Requests[0]);
        explorer.Tab = tab;
        await Loaded(explorer);

        var gates = new List<TaskCompletionSource>();
        samples.BeforeReply = _ =>
        {
            gates.Add(new());
            return gates[^1].Task;
        };
        explorer.Node("Production", "WEB02").ToggleCommand.Execute();
        explorer.Node("Staging").ToggleCommand.Execute();
        explorer.Node("未指定環境").ToggleCommand.Execute();
        Assert.Equal((12, 2), (explorer.RequestCount, explorer.IssueCount));
        await Until(() => gates.Count == 3);
        explorer.Node("Production").ToggleCommand.Execute();
        explorer.Node("Production").ToggleCommand.Execute();
        await Until(() => gates.Count == 4);

        gates.ForEach(g => g.SetResult());
        await Settle();
        Assert.True(explorer.Selection.Scope.IsNone);
        Assert.Equal((0, 0), (explorer.RequestCount, explorer.IssueCount));
        Assert.Empty(explorer.Requests);
        Assert.Empty(explorer.Issues);
        Assert.Null(explorer.Detail);
        Assert.False(explorer.IsLoading);

        samples.BeforeReply = null;
        explorer.Tab = tab == ExplorerTab.Requests ? ExplorerTab.Issues : ExplorerTab.Requests;
        Assert.Equal("0 筆", explorer.RangeText);

        explorer.Selection.ClearFilterCommand.Execute();
        await Loaded(explorer);
        Assert.Equal((18, 4, 1), (explorer.RequestCount, explorer.IssueCount, samples.Imports));
        Assert.Equal(explorer.Tab == ExplorerTab.Requests ? 18 : 4, Math.Max(explorer.Requests.Count, explorer.Issues.Count));
    });

    [Fact]
    public Task D7_merged_order_is_independent_of_the_time_zone() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.M());
        var explorer = await Import(samples);
        Assert.Equal(AllRequestsM, explorer.Requests.Select(Key));
        Assert.Equal("未記錄", explorer.Requests[^1].Time);

        explorer.TimeZone.SelectedIndex = 1;
        Assert.Equal(AllRequestsM, explorer.Requests.Select(Key));
        explorer.Tab = ExplorerTab.Issues;
        await Loaded(explorer);
        Assert.Equal(["1:8", "4:7", "5:6", "7:1"], explorer.Issues.Select(Key));

        // 之後載入的頁面沿用目前時區。
        explorer.Tab = ExplorerTab.Requests;
        await Loaded(explorer);
        Assert.Equal("2026-08-01 06:32:04", explorer.Requests[0].Time);
    });

    [Fact]
    public Task D7_time_zone_and_tree_keep_page_and_selection() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        var explorer = await Import(samples);
        explorer.NextPageCommand.Execute();
        await Loaded(explorer);
        await Open(explorer, explorer.Requests[10]);
        var (row, detail, queries) = (explorer.SelectedRequest, explorer.Detail, samples.RequestQueries.Count);

        explorer.TimeZone.SelectedIndex = 1;
        explorer.Selection.Root.IsExpanded = false;
        explorer.IsSourcePanelOpen = !explorer.IsSourcePanelOpen;
        await Settle();

        Assert.Equal((2, queries), (explorer.PageNumber, samples.RequestQueries.Count));
        Assert.Same(row, explorer.SelectedRequest);
        Assert.Same(detail, explorer.Detail);
    });

    [Fact]
    public Task Time_zone_is_kept_after_the_next_import_and_ignores_replaced_results() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.AB());
        var shell = Shell(samples, Create.Taipei);
        var first = await Import(shell);
        first.TimeZone.SelectedIndex = 1;
        var old = first.Requests[0];
        var second = await Import(shell);
        Assert.NotSame(first, second);
        Assert.Equal("2026-08-01 14:00:00", second.Requests[0].Time);

        second.TimeZone.SelectedIndex = 0;
        Assert.Equal("2026-08-01 22:00:00", second.Requests[0].Time);
        Assert.Equal("2026-08-01 14:00:00", old.Time);
    });

    [Fact]
    public Task Changing_the_time_zone_while_loading_uses_the_new_zone() => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.AB());
        var explorer = await Import(samples);
        var gate = new TaskCompletionSource();
        samples.BeforeReply = _ => gate.Task;
        explorer.File("B.log").ToggleCommand.Execute();
        explorer.TimeZone.SelectedIndex = 1;
        gate.SetResult();
        await Loaded(explorer);
        Assert.Equal("2026-08-01 14:00:00", explorer.Requests[0].Time);

        // 明細仍在查詢時切換。
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        explorer.TimeZone.SelectedIndex = 0;
        await Until(() => explorer.Detail!.Content is not null);
        Assert.Contains(new FieldLine("時間", "2026-08-01 22:00:00 UTC+08:00"), Content(explorer).Facts);
    });

    [Theory]
    [InlineData(0, "本機 · UTC+0")]
    [InlineData(330, "本機 · UTC+5:30")]
    [InlineData(-210, "本機 · UTC-3:30")]
    public Task Local_option_shows_the_offset(int minutes, string expected) => Ui.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.AB());
        var explorer = await Import(samples, TimeZoneInfo.CreateCustomTimeZone("X", TimeSpan.FromMinutes(minutes), "X", "X"));
        Assert.Equal(expected, explorer.TimeZone.Options[0]);
    });

    private static string Key(RowViewModel row) => $"{row.Key.SourceId}:{row.Key.LineNumber}";

    private static RequestDetailContent Content(ExplorerViewModel explorer) => Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);

    private static ShellViewModel Shell(StoredSamples samples, TimeZoneInfo zone) =>
        new(new FakePicker { Next = ["stored"] }, samples, samples, samples, zone);

    private static Task<ExplorerViewModel> Import(StoredSamples samples, TimeZoneInfo? zone = null) =>
        Import(Shell(samples, zone ?? Create.Taipei));

    private static async Task<ExplorerViewModel> Import(ShellViewModel shell)
    {
        shell.OpenFilesCommand.Execute();
        await Until(() => shell.Phase == ShellPhase.Prepared);
        shell.StartImportCommand.Execute();
        await Until(() => shell.Phase == ShellPhase.Results);
        await Loaded(shell.Explorer!);
        return shell.Explorer!;
    }

    private static async Task Open(ExplorerViewModel explorer, RequestRowViewModel row)
    {
        explorer.SelectedRequest = row;
        explorer.OpenDetailCommand.Execute();
        await Until(() => explorer.Detail!.Content is not null);
    }

    private static Task Loaded(ExplorerViewModel explorer) => Until(() => !explorer.IsLoading);

    /// <summary>讓已抵達的回應全部處理完。</summary>
    private static Task Settle() => Task.Delay(50);

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "等候逾時。");
            await Task.Delay(1);
        }
    }

    /// <summary>與 WPF 相同，所有後續動作都回到同一個執行緒。</summary>
    private sealed class Ui : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

        public static Task Run(Func<Task> test) => Task.Run(() =>
        {
            var context = new Ui();
            SetSynchronizationContext(context);
            try
            {
                var task = test();
                task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
                foreach (var (callback, state) in context._queue.GetConsumingEnumerable())
                {
                    callback(state);
                }

                task.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(null);
            }
        });

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // 測試已結束，晚到的回應不需處理。
            }
        }
    }
}
