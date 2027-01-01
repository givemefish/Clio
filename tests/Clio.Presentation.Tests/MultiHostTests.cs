using Clio.Application;
using Clio.Demo;

namespace Clio.Presentation.Tests;

public class MultiHostTests
{
    private const string Daily = "u_ex260801.log";

    private readonly FakePicker _picker = new();
    private readonly DemoBackend _demo = Create.InstantDemo();

    private ShellViewModel Prepare(DemoScenario scenario, IImportService? importer = null, bool folder = false)
    {
        var shell = new ShellViewModel(_picker, _demo, importer ?? _demo, _demo, Create.Taipei);
        Open(shell, scenario, folder);
        return shell;
    }

    private void Open(ShellViewModel shell, DemoScenario scenario, bool folder = false)
    {
        _picker.Next = [DemoPath.Create(scenario, folder)];
        shell.OpenFilesCommand.Execute();
    }

    private ExplorerViewModel Import(DemoScenario scenario)
    {
        var shell = Prepare(scenario);
        shell.StartImportCommand.Execute();
        return shell.Explorer!;
    }

    private static (long, long) Counts(ExplorerViewModel explorer) => (explorer.RequestCount, explorer.IssueCount);

    private static PreparedSourceViewModel Row(ShellViewModel shell, string path) => shell.Preparation!.Rows.Single(r => r.Path == path);

    [Theory]
    [InlineData(DemoScenario.SingleFile, false, "已選 1 / 1 台主機　1 個站台　1 / 1 個檔案")]
    [InlineData(DemoScenario.SingleHost, false, "已選 1 / 1 台主機　2 個站台　3 / 3 個檔案")]
    [InlineData(DemoScenario.MultiHost, true, "已選 4 / 4 台主機　5 個站台　7 / 7 個檔案　未指定主機 1 檔")]
    public void A6_source_panel_opens_by_itself_only_for_several_hosts(DemoScenario scenario, bool open, string summary)
    {
        var explorer = Import(scenario);

        Assert.Equal(open, explorer.IsSourcePanelOpen);
        Assert.Equal(summary, explorer.Selection.SummaryText);
        Assert.Equal("全部來源", explorer.Selection.ScopeText);

        explorer.IsWide = false;
        Assert.False(explorer.IsSourcePanelOpen);
    }

    [Fact]
    public void A6_manual_collapse_survives_tabs_and_keeps_the_list()
    {
        var explorer = Import(DemoScenario.MultiHost);
        explorer.SelectedRequest = explorer.Requests[3];
        explorer.OpenDetailCommand.Execute();
        var rows = explorer.Requests;

        explorer.ToggleSourcePanelCommand.Execute();

        Assert.Same(rows, explorer.Requests);
        Assert.NotNull(explorer.Detail);
        Assert.Same(rows[3], explorer.SelectedRequest);
        explorer.Tab = ExplorerTab.Issues;
        explorer.IsWide = false;
        explorer.IsWide = true;
        Assert.False(explorer.IsSourcePanelOpen);
    }

    [Fact]
    public void A6_narrow_source_and_detail_take_turns()
    {
        var explorer = Import(DemoScenario.MultiHost);
        explorer.IsWide = false;
        explorer.SelectedRequest = explorer.Requests[3];
        explorer.OpenDetailCommand.Execute();

        explorer.ToggleSourcePanelCommand.Execute();
        Assert.True(explorer.IsSourcePanelOpen);
        Assert.Null(explorer.Detail);
        Assert.NotNull(explorer.SelectedRequest);

        explorer.OpenDetailCommand.Execute();
        Assert.False(explorer.IsSourcePanelOpen);
        Assert.NotNull(explorer.Detail);
    }

    [Fact]
    public void A7_parents_show_partial_checks_and_counts()
    {
        var explorer = Import(DemoScenario.MultiHost);
        var production = explorer.Node("Production");
        var web01 = explorer.Node("Production", "WEB01");
        var site = explorer.Node("Production", "WEB01", "W3SVC1");
        var file = explorer.Node("Production", "WEB01", "W3SVC1", Daily);

        explorer.SelectOnly(production);
        Assert.Equal((15, 3), Counts(explorer));
        Assert.Equal((true, "5/5"), (production.IsChecked, production.CountText));
        Assert.Equal((null, "5/7"), (explorer.Selection.Root.IsChecked, explorer.Selection.Root.CountText));

        explorer.SelectOnly(web01);
        Assert.Equal((8, 1), Counts(explorer));
        Assert.Equal((null, "3/5"), (production.IsChecked, production.CountText));

        explorer.SelectOnly(site);
        Assert.Equal((6, 1), Counts(explorer));
        Assert.Equal((null, "2/3"), (web01.IsChecked, web01.CountText));

        explorer.SelectOnly(file);
        Assert.Equal((4, 1), Counts(explorer));
        Assert.Equal((null, "1/2"), (site.IsChecked, site.CountText));
        Assert.Equal("W3SVC1，部分選取，1 / 2 個檔案", site.AccessibleName);
        Assert.Equal("WEB01 / W3SVC1 / " + Daily, Assert.Single(explorer.Selection.Chips).Name);

        // 部分勾選時點選改為全選，再點一次才取消。
        site.ToggleCommand.Execute();
        Assert.True(site.IsChecked);
        site.ToggleCommand.Execute();
        Assert.Equal((0, 0), Counts(explorer));
    }

    [Fact]
    public void Setting_the_check_state_changes_the_filter_once()
    {
        var explorer = Import(DemoScenario.MultiHost);
        var production = explorer.Node("Production");

        production.IsChecked = false;
        Assert.Equal((3, 1), Counts(explorer));
        production.IsChecked = false;
        Assert.Equal((3, 1), Counts(explorer));
        production.IsChecked = true;
        Assert.Equal((18, 4), Counts(explorer));
    }

    [Fact]
    public void Expanding_a_node_never_changes_the_filter()
    {
        var explorer = Import(DemoScenario.MultiHost);
        var rows = explorer.Requests;

        explorer.Node("Production").IsExpanded = false;

        Assert.Same(rows, explorer.Requests);
        Assert.True(explorer.Selection.Scope.IsAll);
    }

    [Fact]
    public void A8_chips_and_counts_follow_one_selection()
    {
        var explorer = Import(DemoScenario.MultiHost);
        explorer.SelectOnly(explorer.Node("Production", "WEB01"), explorer.Node("Production", "WEB03"));
        Assert.Equal((12, 2), Counts(explorer));
        Assert.Equal("已選 2 / 4 台主機　3 個站台　4 / 7 個檔案", explorer.Selection.SummaryText);
        Assert.Equal(["WEB01", "WEB03"], explorer.Selection.Chips.Select(c => c.Name));
        Assert.Null(explorer.Selection.ScopeText);
        Assert.Equal(12, explorer.Requests.Count);
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();

        explorer.Selection.Chips[0].RemoveCommand.Execute();
        Assert.Equal((4, 1), Counts(explorer));
        Assert.Null(explorer.Detail);
        Assert.Null(explorer.SelectedRequest);
        Assert.All(explorer.Requests, r => Assert.Equal("WEB03", r.Host));
        explorer.Tab = ExplorerTab.Issues;
        Assert.Equal("WEB03", Assert.Single(explorer.Issues).Host);

        explorer.Selection.Chips[0].RemoveCommand.Execute();
        Assert.Equal((0, 0), Counts(explorer));
        Assert.Equal("未選取來源", explorer.Selection.ScopeText);
        Assert.Empty(explorer.Issues);
        Assert.True(explorer.IsPageEmpty);
        Assert.Contains("尚未選取來源", explorer.EmptyText);

        explorer.Selection.ClearFilterCommand.Execute();
        Assert.Equal((18, 4), Counts(explorer));
        Assert.Equal(4, explorer.Issues.Count);
        Assert.False(explorer.Selection.ClearFilterCommand.CanExecute());
    }

    [Fact]
    public void Changing_the_filter_returns_to_the_first_page()
    {
        var explorer = Import(DemoScenario.Paging);
        explorer.NextPageCommand.Execute();

        explorer.Selection.Root.ToggleCommand.Execute();
        Assert.Equal((1, "0 筆"), (explorer.PageNumber, explorer.RangeText));
        explorer.Selection.ClearFilterCommand.Execute();

        Assert.Equal("1–200 / 401 筆", explorer.RangeText);
    }

    [Fact]
    public void Late_response_cannot_refill_an_empty_selection()
    {
        var queries = new ManualQueries();
        var importer = new ManualImporter();
        var shell = new ShellViewModel(_picker, _demo, importer, queries, Create.Taipei);
        Open(shell, DemoScenario.Samples);
        shell.StartImportCommand.Execute();
        var session = new SessionId(Guid.NewGuid());
        importer.Finish(new ImportOutcome.Completed(new(session, [Create.Source(1, "A.log", 1, 0)])));

        shell.Explorer!.Selection.Root.ToggleCommand.Execute();
        queries.Requests[0].Result.SetResult(new([Create.Request(session, 1, 3)], 1, 1));

        Assert.Single(queries.Requests);
        Assert.Empty(shell.Explorer.Requests);
        Assert.False(shell.Explorer.IsLoading);
    }

    [Fact]
    public void A9_manual_names_win_over_recomputed_ones()
    {
        var shell = Prepare(DemoScenario.MultiHost, folder: true);
        var preparation = shell.Preparation!;
        Assert.True(preparation is { DetectHosts: true, Recursive: true, SaveRules: false, HasFolders: true });
        Assert.Equal(
            ["s-computername", "資料夾規則", "UNC 主機（推估）", "IP 對照", "s-computername", "資料夾規則", "無法辨識"],
            preparation.Rows.Select(r => r.Evidence));
        var web02 = Row(shell, @"Logs\Production\WEB02\W3SVC1\" + Daily);
        web02.Host = "  web01 ";
        Assert.Equal("手動指定", web02.Evidence);

        preparation.DetectHosts = false;
        Assert.Equal(("  web01 ", "手動指定"), (web02.Host, web02.Evidence));
        Assert.All(preparation.Rows.Where(r => r != web02), r => Assert.Equal(("", "未啟用"), (r.Host, r.Evidence)));
        Assert.Equal("Production", preparation.Rows[0].Environment);

        preparation.Recursive = false;
        Assert.Equal("backup.log", Assert.Single(preparation.Rows).Path);
        Assert.Contains(preparation.Skipped, s => s.Reason == "已關閉遞迴搜尋");

        preparation.Recursive = true;
        preparation.DetectHosts = true;
        Assert.Equal("  web01 ", Row(shell, web02.Path).Host);
        Assert.Equal("WEB03", preparation.Rows[4].Host);

        shell.StartImportCommand.Execute();
        // 大小寫不同視為同一台，保留先出現的寫法。
        Assert.Equal("4/4", shell.Explorer!.Node("Production", "WEB01").CountText);
    }

    [Fact]
    public void A9_cleared_host_stays_unassigned()
    {
        var shell = Prepare(DemoScenario.MultiHost);
        var row = shell.Preparation!.Rows[0];
        row.Host = "";
        Assert.Equal("手動清空", row.Evidence);

        shell.Preparation.DetectHosts = false;
        shell.Preparation.DetectHosts = true;

        Assert.Equal("", row.Host);
        shell.StartImportCommand.Execute();
        Assert.Equal("1/1", shell.Explorer!.Node("Production", "未指定主機").CountText);
    }

    [Fact]
    public void A9_rules_are_listed_first_and_saved_only_after_success()
    {
        var shell = Prepare(DemoScenario.MultiHost);
        var preparation = shell.Preparation!;
        preparation.Rows[3].Host = "NEW02";
        preparation.Rows[4].Host = "NEW03";
        Assert.Empty(preparation.Rules);

        preparation.SaveRules = true;
        Assert.Equal(
            [@"C:\Demo\MultiHost\Logs\Production\WEB02\W3SVC1：Production / NEW02 / W3SVC1", @"C:\Demo\MultiHost\Logs\Production\WEB03\W3SVC1：Production / NEW03 / W3SVC1"],
            preparation.Rules.Select(r => r.Text));
        preparation.Rules[1].RemoveCommand.Execute();
        Assert.Single(preparation.Rules);

        shell.BackCommand.Execute();
        Assert.Empty(_demo.SavedRules);

        Open(shell, DemoScenario.MultiHost);
        Assert.Equal("WEB02", shell.Preparation!.Rows[3].Host);
        Assert.False(shell.Preparation.SaveRules);
        shell.Preparation.Rows[3].Host = "NEW02";
        shell.StartImportCommand.Execute();
        Assert.Empty(_demo.SavedRules);

        Open(shell, DemoScenario.MultiHost);
        shell.Preparation!.Rows[3].Host = "NEW02";
        shell.Preparation.SaveRules = true;
        shell.StartImportCommand.Execute();
        Assert.Equal(new(@"C:\Demo\MultiHost\Logs\Production\WEB02\W3SVC1", "Production", "NEW02", "W3SVC1"), Assert.Single(_demo.SavedRules));
    }

    [Theory]
    [InlineData(DemoScenario.Slow)]
    [InlineData(DemoScenario.Failure)]
    public async Task A9_unfinished_import_does_not_save_rules(DemoScenario scenario)
    {
        var sources = (await _demo.PrepareAsync(new([DemoPath.Create(scenario)]), default)).Sources;
        using var cancellation = new CancellationTokenSource();
        if (scenario == DemoScenario.Slow)
        {
            cancellation.Cancel();
        }

        var outcome = await _demo.ImportAsync(
            new(sources, [new("Logs", null, "WEB01", null)]), new Progress<ImportProgress>(), cancellation.Token);

        Assert.IsNotType<ImportOutcome.Completed>(outcome);
        Assert.Empty(_demo.SavedRules);
    }

    [Fact]
    public async Task A9_cancel_keeps_the_previous_view_and_success_selects_everything()
    {
        var importer = new ManualImporter();
        var shell = Prepare(DemoScenario.MultiHost, importer);
        shell.StartImportCommand.Execute();
        importer.Finish(await _demo.ImportAsync(importer.Request, new Progress<ImportProgress>(), default));
        var explorer = shell.Explorer!;
        explorer.SelectOnly(explorer.Node("未指定環境", "未指定主機"));
        Assert.Equal((1, 1), Counts(explorer));
        Assert.Equal("已選 0 / 4 台主機　0 個站台　1 / 7 個檔案　未指定主機 1 檔", explorer.Selection.SummaryText);

        Open(shell, DemoScenario.MultiHost);
        shell.StartImportCommand.Execute();
        shell.CancelImportCommand.Execute();
        importer.Finish(new ImportOutcome.Canceled());
        Assert.Same(explorer, shell.Explorer);
        Assert.Equal((1, 1), Counts(shell.Explorer!));

        Open(shell, DemoScenario.MultiHost);
        shell.StartImportCommand.Execute();
        importer.Finish(await _demo.ImportAsync(importer.Request, new Progress<ImportProgress>(), default));
        Assert.NotSame(explorer, shell.Explorer);
        Assert.Equal((18, 4), Counts(shell.Explorer!));
    }

    [Fact]
    public void A10_requests_merge_by_time_then_source_order()
    {
        var explorer = Import(DemoScenario.MultiHost);

        Assert.Equal(
            ["WEB01 5", "WEB02 5", "WEB03 5", "UAT01 5", "WEB02 6", "WEB01 6", "WEB03 7", "WEB01 4", "WEB01 5", "WEB03 8",
             "UAT01 6", "WEB01 7", "WEB01 6", "WEB03 9", "WEB02 8", "WEB01 5", "WEB01 9", "未指定主機 3"],
            explorer.Requests.Select(r => $"{r.Host} {r.Line}"));
        Assert.Equal(["2026-08-01 14:32:10", "2026-08-01 14:32:10"], explorer.Requests.Skip(5).Take(2).Select(r => r.Time));
        Assert.Equal("未記錄", explorer.Requests[^1].Time);
    }

    [Fact]
    public void A10_detail_shows_where_each_row_came_from()
    {
        var explorer = Import(DemoScenario.MultiHost);
        explorer.SelectedRequest = explorer.Requests[6];
        explorer.OpenDetailCommand.Execute();
        var request = Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);
        Assert.Equal(("500", "/api/orders", "1,824"), (request.Row.Status, request.Row.Path, request.Row.Duration));
        Assert.Equal(
            [new("環境", "Production"), new("主機", "WEB03"), new("辨識依據", "s-computername"), new("站台", "W3SVC1"),
             new("來源檔案", Daily), new("原始行號", "第 7 行")],
            request.Row.Location);

        explorer.Tab = ExplorerTab.Issues;
        explorer.SelectedIssue = explorer.Issues.Single(i => i.Host == "WEB03");
        explorer.OpenDetailCommand.Execute();
        var issue = Assert.IsType<IssueRowViewModel>(explorer.Detail!.Content);
        Assert.Equal(("欄位數量不符", "未指定"), (issue.Problem, issue.Field));
        Assert.Contains(new("原始行號", "第 6 行"), issue.Location);
    }

    [Fact]
    public void Same_names_stay_separate_and_conflicts_are_not_guessed()
    {
        var shell = Prepare(DemoScenario.Variants);
        Assert.True(shell.Preparation!.HasConflicts);
        Assert.Equal(("", "無法辨識，主機名稱衝突"), (shell.Preparation.Rows[3].Host, shell.Preparation.Rows[3].Evidence));
        shell.Preparation.Rows[3].Host = "WEB09";
        Assert.Equal("手動指定，主機名稱衝突", shell.Preparation.Rows[3].Evidence);
        shell.StartImportCommand.Execute();
        var explorer = shell.Explorer!;

        // 同站台的同名檔各自可選，不同環境的同名主機分開計算。
        Assert.Equal("已選 3 / 3 台主機　2 個站台　4 / 4 個檔案", explorer.Selection.SummaryText);
        var site = explorer.Node("Production", "WEB01", "W3SVC1");
        Assert.Equal([$"{Daily} (1)", $"{Daily} (2)"], site.Children.Select(c => c.Name));

        explorer.SelectOnly(site.Children[1], explorer.Node("Staging", "WEB01"));
        Assert.Equal(["/archive", "/staging"], explorer.Requests.Select(r => r.Path));
        Assert.Equal(
            [$"Production / WEB01 / W3SVC1 / {Daily} (2)", "Staging / WEB01"],
            explorer.Selection.Chips.Select(c => c.Name));
    }

    [Fact]
    public async Task Scope_never_widens_to_all()
    {
        var explorer = Import(DemoScenario.MultiHost);
        var session = explorer.Requests[0].Key.Session;

        async Task<long> Total(SourceScope scope) =>
            (await _demo.GetRequestsAsync(new(session, scope, 1, 200), default)).TotalCount;

        Assert.Equal(18, await Total(SourceScope.All));
        Assert.Equal(0, await Total(SourceScope.None));
        Assert.Equal(0, await Total(SourceScope.Of([])));
        Assert.Equal(0, await Total(SourceScope.Of([99])));
        Assert.Equal(4, await Total(SourceScope.Of([5, 99, 5])));
        Assert.NotEqual(SourceScope.All, SourceScope.None);
        Assert.Equal(SourceScope.Of([2, 1]), SourceScope.Of([1, 2, 2]));
    }

    [Fact]
    public void Failed_update_blocks_the_import_until_it_is_retried()
    {
        var preparer = new FlakyPreparer(_demo);
        var shell = new ShellViewModel(_picker, preparer, _demo, _demo, Create.Taipei);
        Open(shell, DemoScenario.MultiHost);
        preparer.Fail = true;

        shell.Preparation!.DetectHosts = false;
        Assert.True(shell.Preparation.UpdateFailed);
        Assert.False(shell.StartImportCommand.CanExecute());

        preparer.Fail = false;
        shell.Preparation.RetryCommand.Execute();
        Assert.False(shell.Preparation.UpdateFailed);
        Assert.Equal("", shell.Preparation.Rows[0].Host);
        Assert.True(shell.StartImportCommand.CanExecute());
    }

    private sealed class FlakyPreparer(ISourcePreparer inner) : ISourcePreparer
    {
        public bool Fail { get; set; }

        public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken) =>
            Fail ? throw new IOException("SECRET-TOKEN") : inner.PrepareAsync(request, cancellationToken);
    }
}
