using System.Security.Cryptography;
using Clio.Application;

namespace Clio.Import.Tests;

/// <summary>C1、C3–C5、C7 的匯入、取消與失敗，使用實際檔案與真實 DuckDB。</summary>
public sealed class ImportServiceTests : ImportFixture
{
    [Fact]
    public async Task C1_fixed_samples_import_with_their_lines_and_values()
    {
        var paths = WriteSamples();
        Assert.Equal((3, 1), Counts(await ImportAsync(paths[0])));

        var session = await ImportAsync(paths);

        Assert.Equal((4, 3), Counts(session));
        var details = await DetailsAsync(session);
        Assert.Equal([(1, 3L), (1, 5L), (1, 7L), (2, 4L)], details.Select(d => (d.Summary.Key.SourceId, d.Summary.Key.LineNumber)));
        Assert.Equal(new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), details[0].Summary.TimeUtc);
        Assert.Equal((0L, 4294967296L), (details[0].Summary.TimeTakenMilliseconds, details[0].BytesSent));
        Assert.Equal((503, null, null), (details[1].Summary.Status, details[1].Summary.TimeTakenMilliseconds, details[1].BytesSent));
        Assert.Equal(
            [new("sc-status", "503"), new("cs-uri-stem", "/orders"), new("time-taken", "-"), new("x-trace", null)], details[1].Fields);
        var issues = await Store.GetIssuesAsync(new(session.Id, SourceScope.All, 1, 200), default);
        Assert.Equal(
            [(1, 6L, IssueKind.FieldCountMismatch, null), (2, 1L, IssueKind.MissingFieldsDirective, null), (2, 3L, IssueKind.InvalidNumber, "time-taken")],
            issues.Items.Select(i => (i.Key.SourceId, i.Key.LineNumber, i.Kind, i.FieldName)));
    }

    [Fact]
    public async Task Every_numeric_column_reaches_its_own_place()
    {
        var path = Write("a.log", Log(
            "cs-method cs-uri-stem sc-status sc-substatus sc-win32-status sc-bytes cs-bytes time-taken c-ip", "GET /x 1 2 3 4 5 6 198.51.100.7"));

        var detail = Assert.Single(await DetailsAsync(await ImportAsync(path)));

        Assert.Equal(("GET", "/x", 1, 6L), (detail.Summary.Method, detail.Summary.UriStem, detail.Summary.Status, detail.Summary.TimeTakenMilliseconds));
        Assert.Equal((2, 3L, 4L, 5L, "198.51.100.7"),
            (detail.SubStatus, detail.Win32Status, detail.BytesSent, detail.BytesReceived, detail.ClientIp));
    }

    [Theory]
    [InlineData("first batch")]
    [InlineData("during write")]
    [InlineData("last batch")]
    [InlineData("completed")]
    public async Task C3_cancel_keeps_the_previous_result(string moment)
    {
        var paths = WriteSamples();
        var old = await ImportAsync(paths);
        using var cancellation = new CancellationTokenSource();
        switch (moment)
        {
            case "first batch":
                Hooked.AfterWrite = number => CancelWhen(number == 1);
                break;
            case "during write":
                Hooked.BeforeWrite = number =>
                {
                    CancelWhen(number == 2);
                    return Task.CompletedTask;
                };
                break;
            case "last batch":
                Hooked.BeforeComplete = () => CancelWhen(true);
                break;
            default:
                Hooked.AfterComplete = () => CancelWhen(true);
                break;
        }

        var request = Request(await PrepareAsync(paths)) with { RulesToSave = [new(Logs, null, "NEW", null)] };
        var outcome = await Importer(new() { BatchRows = 2 }).ImportAsync(request, new NoProgress(), cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.IsType<ImportOutcome.Canceled>(outcome);
        await AssertOnlyAsync(old, 4, 3);
        AssertReleased(paths);
        Assert.False(File.Exists(RulesPath));
        Hooked.BeforeWrite = null;
        Hooked.AfterWrite = null;
        Hooked.BeforeComplete = Hooked.AfterComplete = null;
        Assert.Equal((4, 3), Counts((await ImportAsync(request)).Session));

        void CancelWhen(bool now)
        {
            if (now)
            {
                cancellation.Cancel();
            }
        }
    }

    [Fact]
    public async Task C3_cancel_after_publication_has_no_effect()
    {
        using var cancellation = new CancellationTokenSource();
        var outcome = await Importer().ImportAsync(Request(await PrepareAsync(WriteSamples())), new NoProgress(), cancellation.Token);
        cancellation.Cancel();

        await AssertOnlyAsync(Assert.IsType<ImportOutcome.Completed>(outcome).Session, 4, 3);
    }

    [Theory]
    [InlineData("denied", ImportFailureReason.AccessDenied)]
    [InlineData("missing", ImportFailureReason.FileNotFound)]
    [InlineData("locked", ImportFailureReason.FileInUse)]
    public async Task C3_unreadable_second_file_keeps_the_previous_result(string problem, ImportFailureReason reason)
    {
        var paths = WriteSamples();
        var old = await ImportAsync(paths);
        var request = Request(await PrepareAsync(paths));
        FileStream? locked = null;
        switch (problem)
        {
            case "denied":
                // 以同名資料夾取代檔案，各平台開啟時都會回報沒有權限。
                File.Delete(paths[1]);
                Directory.CreateDirectory(paths[1]);
                break;
            case "missing":
                File.Delete(paths[1]);
                break;
            default:
                locked = new FileStream(paths[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
        }

        var outcome = await Importer().ImportAsync(request, new NoProgress(), default);

        var failed = Assert.IsType<ImportOutcome.Failed>(outcome);
        Assert.Equal("B.log", failed.FileName);
        if (problem != "locked" || OperatingSystem.IsWindows())
        {
            Assert.Equal(reason, failed.Reason);
        }

        await AssertOnlyAsync(old, 4, 3);
        AssertReleased(paths[0]);
        locked?.Dispose();
        if (Directory.Exists(paths[1]))
        {
            Directory.Delete(paths[1]);
        }

        Assert.Equal((4, 3), Counts(await ImportAsync(WriteSamples())));
    }

    [Theory]
    [InlineData(ImportFailureReason.DiskFull)]
    [InlineData(ImportFailureReason.StorageFailure)]
    public async Task C3_storage_failure_keeps_the_previous_result(ImportFailureReason reason)
    {
        var paths = WriteSamples();
        var old = await ImportAsync(paths);
        Hooked.BeforeWrite = number => number == 2 ? throw new StorageException(reason, "x") : Task.CompletedTask;

        var outcome = await Importer(new() { BatchRows = 2 }).ImportAsync(Request(await PrepareAsync(paths)), new NoProgress(), default);

        Assert.Equal(new ImportOutcome.Failed(reason, null), outcome);
        await AssertOnlyAsync(old, 4, 3);
        AssertReleased(paths);
        Hooked.BeforeWrite = null;
        Assert.Equal((4, 3), Counts(await ImportAsync(paths)));
    }

    [Fact]
    public async Task C4_batches_are_filled_in_order_and_the_rest_is_written()
    {
        var path = Write("five.log", Log("cs-uri-stem", "/1", "/2", "/3", "/4", "/5"));

        await ImportAsync(Request(await PrepareAsync(path)), new() { BatchRows = 2 });

        Assert.Equal([2, 2, 1], Hooked.Batches);
        Assert.Equal(["/1", "/2", "/3", "/4", "/5"], Hooked.Rows.Select(r => r.Summary.UriStem));
    }

    [Fact]
    public async Task C4_oversized_row_is_written_alone()
    {
        var path = Write("large.log", Log("cs-uri-stem", "/1", "/2", "/" + new string('x', 5000), "/4"));

        await ImportAsync(Request(await PrepareAsync(path)), new() { BatchBytes = 4096 });

        Assert.Equal([2, 1, 1], Hooked.Batches);
    }

    [Fact]
    public async Task C4_slow_writer_stops_the_parser()
    {
        var path = Write("many.log", Log("cs-uri-stem", Enumerable.Range(1, 1000).Select(n => $"/{n}")));
        var entered = new TaskCompletionSource();
        var proceed = new TaskCompletionSource();
        Hooked.BeforeWrite = number =>
        {
            entered.TrySetResult();
            return number == 1 ? proceed.Task : Task.CompletedTask;
        };
        long parsed = 0;
        var import = Importer(new() { BatchRows = 10, ProgressInterval = TimeSpan.Zero }).ImportAsync(
            Request(await PrepareAsync(path)), new ActionProgress(p => Interlocked.Exchange(ref parsed, p.RequestCount)), default);
        await entered.Task;
        await Task.Delay(300);

        // 一批寫入中，一批等待送出。
        Assert.InRange(Interlocked.Read(ref parsed), 10, 20);
        Assert.False(import.IsCompleted);

        proceed.SetResult();
        Assert.Equal((1000, 0), Counts(Assert.IsType<ImportOutcome.Completed>(await import).Session));
    }

    [Fact]
    public async Task Progress_is_throttled_and_ends_with_the_totals()
    {
        var path = Write("many.log", Log("cs-uri-stem", Enumerable.Range(1, 5000).Select(n => $"/{n}")));
        var reports = new List<ImportProgress>();

        await Importer(new() { ProgressInterval = TimeSpan.FromHours(1) }).ImportAsync(
            Request(await PrepareAsync(path)), new ActionProgress(reports.Add), default);

        Assert.Equal([new("many.log", 0, 1, 0, 0), new("many.log", 1, 1, 5000, 0)], reports);
    }

    [Fact]
    public async Task C5_secrets_never_reach_storage_or_messages_and_input_is_untouched()
    {
        const string secret = "SECRET-7f3a";
        var path = Write("secret.log",
            Log("date time cs-uri-stem cs-uri-query cs(Cookie) cs(Authorization) cs-username cs(Referer) cs(User-Agent) x-custom s-ip sc-status",
                $"2026-08-01 06:00:00 /ok {secret}=1 id={secret} Bearer+{secret} {secret} http://x/?t={secret} ua-{secret} {secret} 192.0.2.1 200",
                $"2026-08-01 06:00:00 /bad {secret} {secret} {secret} {secret} {secret} {secret} {secret} 192.0.2.1 {secret}",
                $"2026-08-01 {secret} /time {secret} {secret} {secret} {secret} {secret} {secret} {secret} 192.0.2.1 200",
                $"{secret} {secret}",
                "2026-08-01 06:00:00 /dash - - - - - - - - 200"));
        var before = (SHA256.HashData(File.ReadAllBytes(path)), File.GetLastWriteTimeUtc(path));

        var session = await ImportAsync(path);

        Assert.Equal((2, 3), Counts(session));
        var written = string.Join("\n", Hooked.Rows.Select(r => $"{r} {string.Join("|", r.Fields)}").Concat(Hooked.Issues.Select(i => i.ToString())));
        Assert.Contains("x-custom", written);
        Assert.DoesNotContain(secret, written);
        var details = await DetailsAsync(session);
        Assert.Equal(7, details[0].Fields.Count(f => f.Name is not "s-ip" && f.Value is null));
        Assert.Equal("-", details[1].Fields.Single(f => f.Name == "cs(Cookie)").Value);

        // 暫存檔案本身也不含敏感值。DuckDB 在 Windows 會獨占鎖定檔案，只能在其他系統讀取。
        foreach (var file in OperatingSystem.IsWindows() ? [] : Directory.GetFiles(Sessions, "*", SearchOption.AllDirectories))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            Assert.Equal(-1, copy.ToArray().AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(secret)));
        }

        Assert.Equal(before.Item1, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(before.Item2, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task C7_conflict_beyond_the_preview_is_reported_and_unassigned()
    {
        // 中途改變欄序，預覽範圍之外才出現另一台主機與另一個站台。
        var path = Write("W3SVC1/mixed.log",
            Log("s-computername s-sitename cs-uri-stem", Enumerable.Range(1, 300).Select(n => $"WEB01 W3SVC1 /{n}"))
            + Log("cs-uri-stem s-sitename s-computername", "/x W3SVC2 WEB02"));
        var preparation = await PrepareAsync(path);
        var source = Assert.Single(preparation.Sources);
        Assert.Equal(new(null, "WEB01", "W3SVC1", HostEvidence.ComputerName), source.Attribution);

        var guessed = await ImportAsync(Request(preparation));
        Assert.Equal([1], guessed.ChangedSources);
        Assert.Equal(new(null, null, null, HostEvidence.None, true, true), guessed.Session.Sources[0].Attribution);

        // 手動指定可覆蓋並保留提示。清空也算手動指定。
        var manual = source with { Attribution = new(null, "WEB09", null, HostEvidence.Manual), IsSiteManual = true };
        var chosen = await ImportAsync(new ImportRequest([manual], []));
        Assert.Equal([1], chosen.ChangedSources);
        Assert.Equal(new(null, "WEB09", null, HostEvidence.Manual, true, true), chosen.Session.Sources[0].Attribution);
    }

    [Fact]
    public async Task Names_found_beyond_the_preview_replace_weaker_evidence_only()
    {
        var rows = Enumerable.Range(1, 300).Select(n => $"- - 192.0.2.1 /{n}");
        var late = Write("late.log", Log("s-computername s-sitename s-ip cs-uri-stem", [.. rows, "WEB05 W3SVC5 192.0.2.10 /x"]));
        var mapped = Write("mapped.log", Log("s-computername s-sitename s-ip cs-uri-stem", [.. rows, "- - 192.0.2.10 /x"]));
        var rules = new SourceRules([], [new("192.0.2.10", "MAP01")]);
        LogSource Source(string path, HostEvidence evidence) =>
            new(1, 0, "a.log", path, path, new("Production", evidence == HostEvidence.None ? null : "OLD", "W3SVC1", evidence));

        async Task<SourceAttribution> Final(LogSource source) =>
            (await ImportAsync(new ImportRequest([source], []) { Rules = rules })).Session.Sources[0].Attribution;

        Assert.Equal(new("Production", "WEB05", "W3SVC5", HostEvidence.ComputerName), await Final(Source(late, HostEvidence.FolderRule)));
        Assert.Equal(new("Production", "OLD", "W3SVC1", HostEvidence.FolderRule), await Final(Source(mapped, HostEvidence.FolderRule)));
        Assert.Equal(new("Production", "MAP01", "W3SVC1", HostEvidence.ServerIpMap), await Final(Source(mapped, HostEvidence.None)));

        // 關閉自動辨識時不補上主機。
        Assert.Equal(new("Production", null, "W3SVC5", HostEvidence.None), await Final(Source(late, HostEvidence.None) with { DetectHost = false }));
    }

    [Fact]
    public async Task File_still_being_written_by_another_process_can_be_imported()
    {
        var path = Write("a.log", A);
        await using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);

        Assert.Equal((3, 1), Counts(await ImportAsync(path)));
    }

    [Fact]
    public async Task Access_denied_by_the_file_system_is_reported()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Linux 測試可能以 root 執行而不受權限限制，改由上方的同名資料夾驗證。
            return;
        }

        var paths = WriteSamples();
        var request = Request(await PrepareAsync(paths));
        var file = new FileInfo(paths[1]);
        var deny = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.ReadData, System.Security.AccessControl.AccessControlType.Deny);

        // 只讀寫存取清單，一般權限即可執行。
        var access = file.GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
        access.AddAccessRule(deny);
        file.SetAccessControl(access);
        try
        {
            Assert.Equal(new ImportOutcome.Failed(ImportFailureReason.AccessDenied, "B.log"),
                await Importer().ImportAsync(request, new NoProgress(), default));
            Assert.Equal(new("B.log", SkipReason.AccessDenied), Assert.Single((await PrepareAsync(paths)).Skipped));
        }
        finally
        {
            access = file.GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
            access.RemoveAccessRuleSpecific(deny);
            file.SetAccessControl(access);
        }

        Assert.Equal((4, 3), Counts(await ImportAsync(paths)));
    }
}
