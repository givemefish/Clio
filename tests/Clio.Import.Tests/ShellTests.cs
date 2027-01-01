using System.Diagnostics;
using Clio.Application;
using Clio.Presentation;
using Xunit.Abstractions;

namespace Clio.Import.Tests;

/// <summary>以真實服務組裝 ShellViewModel，驗證 C1–C3、C8 的使用流程。</summary>
public sealed class ShellTests(ITestOutputHelper output) : ImportFixture
{
    private readonly FakePicker _picker = new();

    private ShellViewModel Shell(ISourceRuleStore? rules = null, ImportOptions? options = null) => new(
        _picker, new SourcePreparer(rules ?? Rules), new ImportService(Hooked, rules ?? Rules, options), Store, TimeZoneInfo.Utc, Hooked, rules ?? Rules);

    private async Task OpenAsync(ShellViewModel shell, params string[] paths)
    {
        _picker.Next = paths;
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.CanOpen);
    }

    private static async Task StartAsync(ShellViewModel shell)
    {
        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell is { IsBusy: false, Explorer: null or { IsLoading: false } });
    }

    private async Task ImportAsync(ShellViewModel shell, params string[] paths)
    {
        await OpenAsync(shell, paths);
        Assert.Equal(ShellPhase.Prepared, shell.Phase);
        await StartAsync(shell);
    }

    private static (long, long) Counts(ShellViewModel shell) => (shell.Explorer!.RequestCount, shell.Explorer.IssueCount);

    private Task OnlyOneSessionAsync() => UiThread.Until(() => Directory.GetDirectories(Sessions).Length == 1);

    [Fact]
    public Task C1_C2_every_entry_point_imports_and_releases_the_replaced_result() => UiThread.Run(async () =>
    {
        var paths = WriteSamples();
        var shell = Shell();
        await ImportAsync(shell, paths[0]);
        Assert.Equal((3L, 1L), Counts(shell));

        await shell.DropAsync(paths);
        await StartAsync(shell);
        Assert.Equal((4L, 3L), Counts(shell));
        Assert.Null(shell.Notice);
        await OnlyOneSessionAsync();

        _picker.Next = [Logs];
        shell.OpenFolderCommand.Execute();
        await UiThread.Until(() => shell.CanOpen);
        await StartAsync(shell);
        Assert.Equal((4L, 3L), Counts(shell));
        await OnlyOneSessionAsync();

        // 沒有可用檔案時保留舊結果。
        var explorer = shell.Explorer;
        await OpenAsync(shell, Write("other/notes.txt", "x"));
        Assert.Equal(ShellPhase.Results, shell.Phase);
        Assert.Same(explorer, shell.Explorer);
        Assert.Contains("notes.txt", shell.Notice!.Message);

        Assert.Empty(await shell.ShutDownAsync());
        Assert.Empty(Directory.GetDirectories(Sessions));
        Assert.False(shell.CanOpen);
    });

    [Fact]
    public Task C3_cancel_responds_at_once_and_releases_everything() => UiThread.Run(async () =>
    {
        var shell = Shell();
        await ImportAsync(shell, WriteSamples());
        var explorer = shell.Explorer;
        var large = Write("large.log", Log("date time cs-uri-stem sc-status time-taken",
            Enumerable.Range(1, 400_000).Select(n => $"2026-08-01 06:00:00 /item/{n} 200 {n}")));

        foreach (var batches in new[] { 1, 5 })
        {
            Hooked.Batches.Clear();
            await OpenAsync(shell, large);
            shell.StartImportCommand.Execute();
            await UiThread.Until(() => Hooked.Batches.Count >= batches);
            Assert.Equal(ShellPhase.Importing, shell.Phase);

            var clock = Stopwatch.StartNew();
            shell.CancelImportCommand.Execute();
            var responded = clock.Elapsed;
            Assert.Equal(ShellPhase.Canceling, shell.Phase);
            await UiThread.Until(() => !shell.IsBusy);
            output.WriteLine($"第 {batches} 批後取消：畫面回應 {responded.TotalMilliseconds:F2} ms，資源釋放 {clock.ElapsedMilliseconds} ms");

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
            Assert.Same(explorer, shell.Explorer);
            Assert.Equal("匯入已取消", shell.Notice!.Title);
            Assert.Single(Directory.GetDirectories(Sessions));
            AssertReleased(large);
        }

        await ImportAsync(shell, large);
        Assert.Equal((400_000L, 0L), Counts(shell));
    });

    [Fact]
    public Task Closing_during_an_import_cancels_and_cleans_up() => UiThread.Run(async () =>
    {
        var shell = Shell();
        await ImportAsync(shell, WriteSamples());
        var entered = new TaskCompletionSource();
        var proceed = new TaskCompletionSource();
        Hooked.BeforeWrite = _ =>
        {
            entered.TrySetResult();
            return proceed.Task;
        };
        await OpenAsync(shell, Logs);
        shell.StartImportCommand.Execute();
        await entered.Task;

        var closing = shell.ShutDownAsync();
        Assert.Equal(ShellPhase.Canceling, shell.Phase);
        Assert.False(closing.IsCompleted);
        proceed.SetResult();

        Assert.Empty(await closing);
        Assert.Empty(Directory.GetDirectories(Sessions));
    });

    [Fact]
    public Task Slow_preparation_can_be_canceled() => UiThread.Run(async () =>
    {
        var stuck = new StuckPreparer();
        var shell = new ShellViewModel(_picker, stuck, Importer(), Store, TimeZoneInfo.Utc);
        _picker.Next = [Logs];
        shell.OpenFolderCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Preparing);
        Assert.Equal(("正在檢查檔案", "取消", false), (shell.BusyTitle, shell.CancelText, shell.CanOpen));

        shell.CancelImportCommand.Execute();
        await UiThread.Until(() => shell.CanOpen);

        Assert.True(stuck.Token.IsCancellationRequested);
        Assert.Equal((ShellPhase.Empty, null), (shell.Phase, shell.Notice));
    });

    [Fact]
    public Task C7_changes_after_the_preview_are_listed() => UiThread.Run(async () =>
    {
        var path = Write("mixed.log", Log("s-computername cs-uri-stem", [.. Enumerable.Range(1, 300).Select(n => $"WEB01 /{n}"), "WEB02 /x"]));
        var shell = Shell();

        await ImportAsync(shell, path);

        Assert.Equal("匯入完成，有項目需要確認", shell.Notice!.Title);
        Assert.Equal($"{path}：主機名稱衝突，目前未指定主機", Assert.Single(shell.Notice.Details!));
        Assert.Contains(new("辨識依據", "無法辨識，主機名稱衝突"), shell.Explorer!.Requests[0].Location);
    });

    [Fact]
    public Task C8_rules_are_saved_only_after_a_chosen_and_successful_import() => UiThread.Run(async () =>
    {
        var web2 = Write("web2/a.log", Log("s-ip cs-uri-stem", "192.0.2.10 /a"));
        var web3 = Write("web3/a.log", Log("s-ip cs-uri-stem", "192.0.2.11 /a"));
        var shell = Shell();

        // 返回。
        await Edit(save: true);
        shell.BackCommand.Execute();
        Assert.False(File.Exists(RulesPath));

        // 取消。
        await Edit(save: true);
        Hooked.BeforeWrite = _ =>
        {
            shell.CancelImportCommand.Execute();
            return Task.CompletedTask;
        };
        await StartAsync(shell);
        Assert.Equal("匯入已取消", shell.Notice!.Title);
        Assert.False(File.Exists(RulesPath));

        // 失敗。
        await Edit(save: true);
        Hooked.BeforeWrite = _ => throw new StorageException(ImportFailureReason.DiskFull, "x");
        await StartAsync(shell);
        Assert.Contains("磁碟空間不足", shell.Notice!.Message);
        Assert.False(File.Exists(RulesPath));
        Hooked.BeforeWrite = null;

        // 成功但未勾選。
        await Edit(save: false);
        await StartAsync(shell);
        Assert.False(File.Exists(RulesPath));

        // 勾選成功，只保留沒有移除的規則。
        await Edit(save: true);
        Assert.Equal(4, shell.Preparation!.Rules.Count);
        shell.Preparation.Rules.Single(r => r.Text.StartsWith(Path.GetDirectoryName(web3)!)).RemoveCommand.Execute();
        shell.Preparation.Rules.Single(r => r.Text == "伺服器 IP 192.0.2.10：NEW2").RemoveCommand.Execute();
        await StartAsync(shell);
        Assert.Null(shell.Notice);
        var saved = await Rules.LoadAsync(default);
        Assert.Equal([new(Path.GetDirectoryName(web2)!, null, "NEW2", null)], saved.Folders);
        Assert.Equal([new("192.0.2.11", "NEW3")], saved.ServerIps);

        // 下次自動套用，移除後不再套用。
        await OpenAsync(shell, web2, web3);
        Assert.Equal([("NEW2", "資料夾規則"), ("NEW3", "IP 對照")], shell.Preparation!.Rows.Select(r => (r.Host, r.Evidence)));
        Assert.Equal(2, shell.Preparation.SavedRules.Count);
        shell.Preparation.SavedRules[0].RemoveCommand.Execute();
        await UiThread.Until(() => shell.Preparation.SavedRules.Count == 1);
        Assert.Equal(["", "NEW3"], shell.Preparation.Rows.Select(r => r.Host));
        Assert.Empty((await Rules.LoadAsync(default)).Folders);

        async Task Edit(bool save)
        {
            await OpenAsync(shell, web2, web3);
            shell.Preparation!.Rows[0].Host = "NEW2";
            shell.Preparation.Rows[1].Host = "NEW3";
            shell.Preparation.SaveRules = save;
        }
    });

    [Fact]
    public Task C8_failed_rule_save_keeps_the_import() => UiThread.Run(async () =>
    {
        // 規則檔的位置是資料夾，寫入必定失敗。
        Directory.CreateDirectory(RulesPath);
        var shell = Shell();
        await OpenAsync(shell, WriteSamples());
        Assert.Contains("無法讀取已儲存的規則", shell.Preparation!.SavedRulesProblem);
        foreach (var row in shell.Preparation.Rows)
        {
            row.Host = "WEB01";
        }

        shell.Preparation.SaveRules = true;
        await StartAsync(shell);

        Assert.Equal((4L, 3L), Counts(shell));
        Assert.Equal(4, shell.Explorer!.Requests.Count);
        Assert.Contains("對應規則未能儲存", shell.Notice!.Message);
        Assert.False(File.Exists(RulesPath + ".tmp"));
    });

    private sealed class StuckPreparer : ISourcePreparer
    {
        public CancellationToken Token { get; private set; }

        public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken)
        {
            Token = cancellationToken;
            return new TaskCompletionSource<SourcePreparation>().Task;
        }
    }
}
