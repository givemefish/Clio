using Clio.Application;
using Clio.Demo;

namespace Clio.Presentation.Tests;

public class ShellViewModelTests
{
    private readonly FakePicker _picker = new();
    private readonly ManualImporter _importer = new();
    private readonly DemoBackend _demo = Create.InstantDemo();

    /// <summary>準備與查詢使用合成資料，匯入由測試控制。</summary>
    private ShellViewModel ManualShell() => new(_picker, _demo, _importer, _demo, Create.Taipei);

    private ShellViewModel DemoShell() => new(_picker, _demo, _demo, _demo, Create.Taipei);

    private void Import(ShellViewModel shell, DemoScenario scenario)
    {
        Open(shell, scenario);
        shell.StartImportCommand.Execute();
    }

    private void Open(ShellViewModel shell, DemoScenario scenario)
    {
        _picker.Next = [DemoPath.Create(scenario)];
        shell.OpenFilesCommand.Execute();
    }

    private async Task<ImportOutcome> SampleOutcome()
    {
        var preparation = await _demo.PrepareAsync(new([DemoPath.Create(DemoScenario.Samples)]), default);
        return await _demo.ImportAsync(new(preparation.Sources, []), new Progress<ImportProgress>(), default);
    }

    [Theory]
    [InlineData("files")]
    [InlineData("folder")]
    [InlineData("drop")]
    public async Task A1_every_entry_point_reaches_the_same_preparation(string entry)
    {
        var shell = DemoShell();
        _picker.Next = [DemoPath.Create(DemoScenario.Samples)];

        switch (entry)
        {
            case "files":
                shell.OpenFilesCommand.Execute();
                break;
            case "folder":
                shell.OpenFolderCommand.Execute();
                break;
            default:
                await shell.DropAsync([@"C:\logs\web01.log"]);
                break;
        }

        Assert.Equal(ShellPhase.Prepared, shell.Phase);
        Assert.Equal(["A.log", "B.log"], shell.Preparation!.Rows.Select(r => r.Path));
        Assert.False(shell.Preparation.ReplacesResults);
    }

    [Fact]
    public void A1_canceling_the_picker_keeps_the_empty_screen()
    {
        var shell = DemoShell();

        shell.OpenFilesCommand.Execute();

        Assert.Equal(ShellPhase.Empty, shell.Phase);
        Assert.Null(shell.Notice);
        Assert.True(shell.OpenFilesCommand.CanExecute());
    }

    [Fact]
    public void A1_canceling_the_picker_or_going_back_keeps_existing_results()
    {
        var shell = DemoShell();
        Import(shell, DemoScenario.Samples);
        var explorer = shell.Explorer;

        _picker.Next = [];
        shell.OpenFilesCommand.Execute();
        Assert.Equal(ShellPhase.Results, shell.Phase);

        Open(shell, DemoScenario.Paging);
        Assert.True(shell.Preparation!.ReplacesResults);
        shell.BackCommand.Execute();

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Same(explorer, shell.Explorer);
        Assert.Equal(4, shell.Explorer!.RequestCount);
    }

    [Fact]
    public void Opening_twice_while_the_picker_is_open_asks_once()
    {
        var shell = DemoShell();
        _picker.Pending = new();

        shell.OpenFilesCommand.Execute();
        shell.OpenFolderCommand.Execute();

        Assert.False(shell.CanOpen);
        Assert.Equal(1, _picker.Calls);
        _picker.Pending.SetResult([]);
        Assert.True(shell.CanOpen);
    }

    [Fact]
    public async Task Selection_without_usable_files_does_not_start_and_explains_why()
    {
        var shell = DemoShell();
        Import(shell, DemoScenario.Samples);

        await shell.DropAsync([@"C:\logs\notes.txt"]);

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Equal(NoticeKind.Warning, shell.Notice!.Kind);
        Assert.Contains("notes.txt（不是 .log 檔案）", shell.Notice.Message);
    }

    [Fact]
    public async Task Dropping_duplicates_and_mixed_files_lists_what_was_skipped()
    {
        var shell = DemoShell();

        await shell.DropAsync([@"C:\logs\web.LOG", @"c:\LOGS\web.log", @"C:\logs\notes.txt"]);

        Assert.Equal(ShellPhase.Prepared, shell.Phase);
        Assert.Equal([new("web.log", "重複選取"), new("notes.txt", "不是 .log 檔案")], shell.Preparation!.Skipped);
    }

    [Fact]
    public async Task A2_only_one_import_runs_and_cancel_is_sent_once()
    {
        var shell = ManualShell();
        Import(shell, DemoScenario.Samples);
        Assert.Equal(ShellPhase.Importing, shell.Phase);

        // 匯入中的其他入口都不生效。
        shell.OpenFilesCommand.Execute();
        shell.OpenFolderCommand.Execute();
        shell.StartImportCommand.Execute();
        await shell.DropAsync([@"C:\logs\web01.log"]);
        Assert.Equal(1, _importer.Calls);
        Assert.Equal(1, _picker.Calls);
        Assert.False(shell.CanOpen);

        shell.CancelImportCommand.Execute();
        Assert.Equal(ShellPhase.Canceling, shell.Phase);
        Assert.Equal("正在取消", shell.BusyTitle);
        Assert.False(shell.CancelImportCommand.CanExecute());
        shell.CancelImportCommand.Execute();
        Assert.Equal(1, _importer.Cancellations);

        // 資源釋放前仍不能再匯入。
        Assert.False(shell.CanOpen);
        _importer.Finish(new ImportOutcome.Canceled());
        Assert.Equal(ShellPhase.Empty, shell.Phase);
        Assert.Equal("匯入已取消", shell.Notice!.Title);

        Import(shell, DemoScenario.Samples);
        Assert.Equal(2, _importer.Calls);
        Assert.Equal(ShellPhase.Importing, shell.Phase);
        Assert.Null(shell.Notice);
    }

    [Fact]
    public async Task Canceling_returns_to_the_previous_results()
    {
        var shell = ManualShell();
        Import(shell, DemoScenario.Samples);
        _importer.Finish(await SampleOutcome());
        var explorer = shell.Explorer!;
        explorer.SelectOnly(explorer.File("B.log"));

        Import(shell, DemoScenario.Samples);
        shell.CancelImportCommand.Execute();
        _importer.Throw(new OperationCanceledException());

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Same(explorer, shell.Explorer);
        Assert.Equal(SourceScope.Of([2]), shell.Explorer!.Selection.Scope);
        Assert.Contains("上次的結果", shell.Notice!.Message);
    }

    [Fact]
    public async Task Completion_that_wins_the_race_against_cancel_is_shown()
    {
        var shell = ManualShell();
        Import(shell, DemoScenario.Samples);
        shell.CancelImportCommand.Execute();

        _importer.Finish(await SampleOutcome());

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Null(shell.Notice);
    }

    [Fact]
    public void Progress_is_shown_and_late_reports_are_ignored()
    {
        // 代替 UI 執行緒的訊息佇列，進度立即送達。
        SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
        var shell = ManualShell();
        Import(shell, DemoScenario.Samples);
        var first = _importer.Progress!;

        first.Report(new("B.log", 1, 2, 1234, 1));
        Assert.Equal("正在匯入 B.log", shell.BusyTitle);
        Assert.Equal("已完成 1 / 2 個檔案，已處理 1,234 筆請求、1 筆解析問題", shell.ProgressText);

        shell.CancelImportCommand.Execute();
        _importer.Finish(new ImportOutcome.Canceled());
        Import(shell, DemoScenario.Samples);
        first.Report(new("old.log", 2, 2, 9, 9));

        Assert.Equal("正在匯入", shell.BusyTitle);
    }

    [Fact]
    public void A5_failure_keeps_old_results_and_retry_uses_the_same_sources()
    {
        var shell = DemoShell();
        Import(shell, DemoScenario.Samples);
        var explorer = shell.Explorer;

        Import(shell, DemoScenario.Failure);

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Same(explorer, shell.Explorer);
        Assert.Equal((4, 3), (shell.Explorer!.RequestCount, shell.Explorer.IssueCount));
        Assert.Equal("無法匯入 B.log", shell.Notice!.Title);
        Assert.Contains("沒有讀取權限", shell.Notice.Message);
        Assert.True(shell.RetryImportCommand.CanExecute());

        var manual = ManualShell();
        Import(manual, DemoScenario.Samples);
        var request = _importer.Request;
        _importer.Finish(new ImportOutcome.Failed(ImportFailureReason.DiskFull, null));
        manual.RetryImportCommand.Execute();
        Assert.Equal(2, _importer.Calls);
        Assert.Same(request, _importer.Request);
        Assert.Equal(ShellPhase.Importing, manual.Phase);
    }

    [Fact]
    public void Unexpected_import_error_does_not_expose_the_exception_text()
    {
        var shell = ManualShell();
        Import(shell, DemoScenario.Samples);

        _importer.Throw(new IOException("SECRET-TOKEN"));

        Assert.Equal(ShellPhase.Empty, shell.Phase);
        Assert.Equal("匯入失敗", shell.Notice!.Title);
        Assert.DoesNotContain("SECRET-TOKEN", shell.Notice.ToString());
    }

    [Fact]
    public void A5_empty_import_shows_an_empty_result()
    {
        var shell = DemoShell();
        Import(shell, DemoScenario.Samples);

        Import(shell, DemoScenario.Empty);

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.True(shell.Explorer!.IsSessionEmpty);
        Assert.Equal("0 筆", shell.Explorer.RangeText);
    }

    [Fact]
    public void A5_issue_only_import_opens_the_issue_tab()
    {
        var shell = DemoShell();

        Import(shell, DemoScenario.IssuesOnly);

        Assert.Equal(ExplorerTab.Issues, shell.Explorer!.Tab);
        Assert.Equal(2, shell.Explorer.Issues.Count);
    }

    [Fact]
    public void Slow_demo_can_be_canceled_and_waits_for_cleanup()
    {
        var cleanup = new TaskCompletionSource();
        var demo = new DemoBackend((_, token) => token.CanBeCanceled ? Task.Delay(Timeout.Infinite, token) : cleanup.Task);
        var shell = new ShellViewModel(_picker, demo, demo, demo, Create.Taipei);
        Import(shell, DemoScenario.Slow);

        shell.CancelImportCommand.Execute();

        Assert.True(SpinWait.SpinUntil(() => shell.Phase == ShellPhase.Canceling, 1000));
        cleanup.SetResult();
        Assert.True(SpinWait.SpinUntil(() => shell.Phase == ShellPhase.Empty, 5000));
        Assert.Equal("匯入已取消", shell.Notice!.Title);
    }
}
