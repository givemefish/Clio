using Clio.Application;
using Clio.Demo;

namespace Clio.Presentation.Tests;

/// <summary>PR #4 驗收 R1–R4 的回歸測試。</summary>
public class PreparationTests
{
    private readonly FakePicker _picker = new();
    private readonly DemoBackend _demo = Create.InstantDemo();

    private ShellViewModel Shell(ISourcePreparer? preparer = null) => new(_picker, preparer ?? _demo, _demo, _demo, Create.Taipei);

    private PreparationViewModel Open(ShellViewModel shell, DemoScenario scenario, bool folder = false)
    {
        _picker.Next = [DemoPath.Create(scenario, folder)];
        shell.OpenFilesCommand.Execute();
        return shell.Preparation!;
    }

    private PreparationViewModel Open(Func<SourceRequest, LogSource[]> sources) =>
        Open(Shell(new StubPreparer(sources)), DemoScenario.Samples);

    private static LogSource Source(int id, string fullPath, string previewPath, SourceAttribution? attribution = null) =>
        new(id, id - 1, "a.log", fullPath, previewPath, attribution ?? SourceAttribution.Unknown);

    [Fact]
    public async Task R1_cancel_after_the_last_report_publishes_nothing()
    {
        var sources = (await _demo.PrepareAsync(new([DemoPath.Create(DemoScenario.MultiHost)]), default)).Sources;
        var existing = new FolderRule(@"C:\Old", null, "OLD", null);
        await _demo.ImportAsync(new(sources, [existing]), new Progress<ImportProgress>(), default);
        using var cancellation = new CancellationTokenSource();

        var outcome = await _demo.ImportAsync(
            new(sources, [new(@"C:\New", null, "NEW", null)]),
            new ActionProgress(p =>
            {
                if (p.CompletedFiles == p.TotalFiles)
                {
                    cancellation.Cancel();
                }
            }),
            cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.IsType<ImportOutcome.Canceled>(outcome);
        Assert.Equal(existing, Assert.Single(_demo.SavedRules));
    }

    [Fact]
    public void R1_cancel_after_the_last_report_keeps_the_previous_view()
    {
        // 代替 UI 執行緒的訊息佇列，進度立即送達。
        SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
        var shell = Shell();
        Open(shell, DemoScenario.Samples);
        shell.StartImportCommand.Execute();
        var explorer = shell.Explorer;

        Open(shell, DemoScenario.MultiHost);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Progress) && shell.Progress is { CompletedFiles: 7 })
            {
                shell.CancelImportCommand.Execute();
            }
        };
        shell.StartImportCommand.Execute();

        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Same(explorer, shell.Explorer);
        Assert.Equal(4, shell.Explorer!.Requests.Count);
        Assert.Equal("匯入已取消", shell.Notice!.Title);
    }

    [Fact]
    public async Task R1_cancel_after_publication_keeps_the_completed_result()
    {
        var sources = (await _demo.PrepareAsync(new([DemoPath.Create(DemoScenario.Samples)]), default)).Sources;
        using var cancellation = new CancellationTokenSource();

        var outcome = await _demo.ImportAsync(new(sources, []), new Progress<ImportProgress>(), cancellation.Token);
        cancellation.Cancel();

        var session = Assert.IsType<ImportOutcome.Completed>(outcome).Session;
        Assert.Equal(4, (await _demo.GetRequestsAsync(new(session.Id, SourceScope.All, 1, 200), default)).TotalCount);
    }

    [Fact]
    public void R2_known_conflict_survives_every_change()
    {
        var shell = Shell();
        var preparation = Open(shell, DemoScenario.Variants);
        var mixed = preparation.Rows[3];
        Assert.Contains("目前未指定主機", preparation.ConflictText);

        preparation.DetectHosts = false;
        Assert.Equal(("", "未啟用，主機名稱衝突"), (mixed.Host, mixed.Evidence));
        Assert.Contains("目前未指定主機", preparation.ConflictText);

        mixed.Host = "WEB09";
        Assert.Equal("手動指定，主機名稱衝突", mixed.Evidence);
        Assert.Equal("1 個檔案的主機名稱互相衝突，已採用手動指定的主機。", preparation.ConflictText);

        preparation.DetectHosts = true;
        Assert.Equal(("WEB09", "手動指定，主機名稱衝突"), (mixed.Host, mixed.Evidence));

        mixed.Host = "";
        Assert.Equal("手動清空，主機名稱衝突", mixed.Evidence);
        Assert.Contains("目前未指定主機", preparation.ConflictText);

        mixed.Host = "WEB09";
        preparation.DetectHosts = false;
        shell.StartImportCommand.Execute();
        var row = shell.Explorer!.Requests.Single(r => r.Path == "/mixed");
        Assert.Contains(new("主機", "WEB09"), row.Location);
        Assert.Contains(new("辨識依據", "手動指定，主機名稱衝突"), row.Location);
    }

    [Fact]
    public void R2_conflict_is_cleared_when_detection_no_longer_finds_it()
    {
        var conflict = true;
        var preparation = Open(r => [Source(1, @"C:\Logs\a.log", "a.log",
            SourceAttribution.Unknown with { HasConflict = r.DetectHosts && conflict })]);
        Assert.True(preparation.HasConflicts);

        preparation.DetectHosts = false;
        Assert.True(preparation.HasConflicts);
        conflict = false;
        preparation.DetectHosts = true;

        Assert.False(preparation.HasConflicts);
    }

    [Fact]
    public void R3_files_in_the_chosen_root_get_a_rule()
    {
        var preparation = Open(Shell(), DemoScenario.MultiHost, folder: true);
        preparation.Recursive = false;
        Assert.Single(preparation.Rows).Host = "WEB09";

        preparation.SaveRules = true;

        Assert.Equal(@"C:\Demo\MultiHost：未指定環境 / WEB09 / 未指定站台", Assert.Single(preparation.Rules).Text);
    }

    [Fact]
    public void R3_same_relative_path_under_two_roots_stays_separate()
    {
        var preparation = Open(_ => [Source(1, @"C:\A\Logs\a.log", @"Logs\a.log"), Source(2, @"D:\B\Logs\a.log", @"Logs\a.log")]);
        preparation.Rows[0].Host = "WEB01";
        preparation.Rows[1].Host = "WEB02";
        preparation.SaveRules = true;
        Assert.Equal(
            [@"C:\A\Logs：未指定環境 / WEB01 / 未指定站台", @"D:\B\Logs：未指定環境 / WEB02 / 未指定站台"],
            preparation.Rules.Select(r => r.Text));

        preparation.Rules[0].RemoveCommand.Execute();
        Assert.StartsWith(@"D:\B\Logs", Assert.Single(preparation.Rules).Text);
        preparation.Rows[0].Host = "WEB03";
        Assert.Single(preparation.Rules);

        // 重新勾選會再次列出移除的規則。
        preparation.SaveRules = false;
        preparation.SaveRules = true;
        Assert.Equal(2, preparation.Rules.Count);
    }

    [Fact]
    public void R3_one_folder_needs_one_attribution_ignoring_case()
    {
        var preparation = Open(_ => [Source(1, @"C:\Logs\a.log", "a.log"), Source(2, @"c:\LOGS\b.log", "b.log")]);
        preparation.SaveRules = true;
        preparation.Rows[0].Host = "WEB01";
        Assert.Empty(preparation.Rules);

        preparation.Rows[1].Host = "web01";

        Assert.Equal(@"C:\Logs：未指定環境 / WEB01 / 未指定站台", Assert.Single(preparation.Rules).Text);
    }

    [Theory]
    [InlineData(@"C:\a.log", @"C:\")]
    [InlineData(@"C:\Logs\a.log", @"C:\Logs")]
    [InlineData(@"\\WEB01\Logs\a.log", @"\\WEB01\Logs")]
    public void R3_folder_comes_from_the_full_path(string path, string folder) => Assert.Equal(folder, Source(1, path, "a.log").Folder);

    [Fact]
    public void R4_manual_values_follow_the_path_ignoring_case()
    {
        var preparation = Open(r =>
            [Source(1, r.Recursive ? @"C:\Logs\A.log" : @"c:\logs\a.LOG", "A.log", new("Production", "WEB01", "W3SVC1", HostEvidence.ComputerName))]);
        var row = preparation.Rows[0];
        row.Environment = "Staging";
        row.Host = "WEB09";
        row.Site = "";

        preparation.Recursive = false;

        Assert.Equal(("Staging", "WEB09", ""), (preparation.Rows[0].Environment, preparation.Rows[0].Host, preparation.Rows[0].Site));
        preparation.Rows[0].Host = "";
        preparation.Recursive = true;
        Assert.Equal(("", "手動清空"), (preparation.Rows[0].Host, preparation.Rows[0].Evidence));
    }

    private sealed class StubPreparer(Func<SourceRequest, LogSource[]> sources) : ISourcePreparer
    {
        public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new SourcePreparation(sources(request), [], HasFolders: true));
    }

    private sealed class ActionProgress(Action<ImportProgress> handler) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => handler(value);
    }
}
