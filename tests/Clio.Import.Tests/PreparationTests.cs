using Clio.Application;

namespace Clio.Import.Tests;

/// <summary>C1、C2、C6、C7 的來源準備與歸屬推估。</summary>
public sealed class PreparationTests : ImportFixture
{
    [Fact]
    public async Task C1_files_folder_and_duplicates_share_one_list()
    {
        var paths = WriteSamples();

        var files = await PrepareAsync(paths);
        var folder = await PrepareAsync(Logs);
        Assert.Equal(paths, files.Sources.Select(s => s.FullPath));
        Assert.Equal(files.Sources, folder.Sources);
        Assert.False(files.HasFolders);
        Assert.True(folder.HasFolders);

        // 同一路徑的不同寫法，以及資料夾內已選取的檔案。
        var upper = Path.Combine(Logs, ".", OperatingSystem.IsWindows() ? "a.LOG" : "A.log");
        var mixed = await PrepareAsync(paths[1], upper, paths[0], Logs);
        Assert.Equal(["B.log", "A.log"], mixed.Sources.Select(s => s.DisplayName), StringComparer.OrdinalIgnoreCase);
        Assert.Equal([(1, 0), (2, 1)], mixed.Sources.Select(s => (s.Id, s.Order)));
        Assert.Equal(3, mixed.Skipped.Count(s => s.Reason == SkipReason.Duplicate));
    }

    [Fact]
    public async Task C2_folders_are_recursive_sorted_and_explained()
    {
        var first = Path.GetDirectoryName(Write("web1/u_ex.log", A))!;
        var second = Path.GetDirectoryName(Write("web2/u_ex.log", B))!;
        Write("web1/sub/Z.LOG", A);
        Write("web1/sub/deep/b.log", A);
        Write("web1/notes.txt", "x");

        var top = await Preparer().PrepareAsync(new([second, first], Recursive: false), default);
        Assert.Equal([Path.Combine(second, "u_ex.log"), Path.Combine(first, "u_ex.log")], top.Sources.Select(s => s.FullPath));
        Assert.Equal([new("notes.txt", SkipReason.NotLogFile), new("sub", SkipReason.Subfolder)], top.Skipped);

        var all = await PrepareAsync(second, first);
        Assert.Equal(
            [Path.Combine("web2", "u_ex.log"), Path.Combine("web1", "sub", "deep", "b.log"), Path.Combine("web1", "sub", "Z.LOG"), Path.Combine("web1", "u_ex.log")],
            all.Sources.Select(s => Path.GetRelativePath(Logs, s.FullPath)));
        Assert.Equal([new("notes.txt", SkipReason.NotLogFile)], all.Skipped);
        Assert.Equal(4, all.Sources.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public async Task C2_directory_links_do_not_loop()
    {
        WriteSamples();
        var loop = Path.Combine(Logs, "loop");
        await CreateLinkAsync(loop, Logs);

        var result = await PrepareAsync(Logs, loop);

        Assert.Equal(2, result.Sources.Count);
        Assert.Equal([new("loop", SkipReason.DirectoryLink), new("loop", SkipReason.DirectoryLink)], result.Skipped);
        Directory.Delete(loop);
    }

    [Fact]
    public async Task C2_missing_and_unusable_items_are_reported_without_failing()
    {
        var missing = Path.Combine(Logs, "missing.log");
        var result = await PrepareAsync(missing, Write("notes.txt", "x"), "", "bad\0name.log");

        Assert.Empty(result.Sources);
        Assert.Equal(new("missing.log", SkipReason.NotFound), result.Skipped[0]);
        Assert.Equal(new("notes.txt", SkipReason.NotLogFile), result.Skipped[1]);
        Assert.Equal(4, result.Skipped.Count);

        // 空資料夾。
        Directory.CreateDirectory(Path.Combine(Logs, "empty"));
        var empty = await PrepareAsync(Path.Combine(Logs, "empty"));
        Assert.Empty(empty.Sources);
        Assert.True(empty.HasFolders);
    }

    [Fact]
    public async Task Locked_file_is_skipped_with_its_reason()
    {
        var paths = WriteSamples();
        await using var locked = new FileStream(paths[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = await PrepareAsync(paths);

        // 只有 Windows 強制檔案鎖定。Linux 的 .NET 以建議鎖定模擬，讀取端同樣會被拒絕。
        Assert.Equal("A.log", Assert.Single(result.Sources).DisplayName);
        var reason = Assert.Single(result.Skipped).Reason;
        Assert.True(OperatingSystem.IsWindows() ? reason == SkipReason.FileInUse : reason is SkipReason.FileInUse or SkipReason.Unreadable);
    }

    [Fact]
    public async Task Preparation_can_be_canceled()
    {
        WriteSamples();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Preparer().PrepareAsync(new([Logs]), new(canceled: true)));
    }

    [Fact]
    public async Task C6_each_fallback_is_used_when_the_stronger_one_is_removed()
    {
        // 檔案放在 UNC 無法在測試環境建立，因此路徑以字串模擬，內容仍取自實際檔案的欄位。
        const string unc = @"\\FILESRV\Logs\W3SVC2\u_ex.log";
        var folderRule = new SourceRules([new(@"\\filesrv\LOGS\w3svc2", "Production", "RULE01", null)], [new("192.0.2.10", "MAP01")]);
        var ipOnly = folderRule with { Folders = [] };
        var full = await SeenAsync(folderRule, "s-computername s-ip c-ip cs-host", "WEB01 192.0.2.10 198.51.100.7 shop.example");
        var noName = await SeenAsync(folderRule, "s-computername s-ip c-ip cs-host", "- 192.0.2.10 198.51.100.7 shop.example");

        Assert.Equal(("WEB01", HostEvidence.ComputerName), Host(unc, full, folderRule));
        Assert.Equal(("RULE01", HostEvidence.FolderRule), Host(unc, noName, folderRule));
        Assert.Equal(("FILESRV", HostEvidence.UncServer), Host(unc, noName, ipOnly));
        Assert.Equal(("MAP01", HostEvidence.ServerIpMap), Host(@"D:\Logs\u_ex.log", noName, ipOnly));
        var unmapped = await SeenAsync(SourceRules.Empty, "s-ip c-ip cs-host X-Forwarded-For", "192.0.2.10 198.51.100.7 shop.example 203.0.113.9");
        Assert.Equal((null, HostEvidence.None), Host(@"D:\Logs\u_ex.log", unmapped, SourceRules.Empty));

        // 關閉自動辨識只影響主機。
        var off = AttributionResolver.Resolve(Source(unc) with { DetectHost = false }, full, folderRule);
        Assert.Equal(new("Production", null, "W3SVC2", HostEvidence.None), off);
    }

    [Theory]
    [InlineData(@"\\WEB01\c$\a.log", "WEB01")]
    [InlineData(@"\\?\C:\Logs\a.log", null)]
    [InlineData(@"\\.\C:\Logs\a.log", null)]
    [InlineData(@"C:\Logs\a.log", null)]
    public void Unc_server_excludes_device_paths(string path, string? server) => Assert.Equal(server, AttributionResolver.UncServer(path));

    [Theory]
    [InlineData(@"D:\Logs\W3SVC1", "W3SVC1")]
    [InlineData(@"D:\Logs\w3svc12", "w3svc12")]
    [InlineData(@"D:\W3SVC1\archive", null)]
    [InlineData(@"D:\Logs\W3SVC", null)]
    [InlineData(@"D:\Logs\W3SVC1-old", null)]
    public void C7_site_falls_back_to_the_direct_folder(string folder, string? site) =>
        Assert.Equal(site, AttributionResolver.SiteFolder(folder));

    [Fact]
    public async Task C7_site_field_wins_over_the_folder_and_conflicts_are_flagged()
    {
        var named = Write("W3SVC7/a.log", Log("s-sitename cs-uri-stem", "W3SVC3 /a", "w3svc3 /b"));
        var conflict = Write("W3SVC8/b.log", Log("s-sitename cs-uri-stem", "W3SVC3 /a", "W3SVC4 /b"));
        var fallback = Write("W3SVC9/c.log", Log("s-sitename cs-uri-stem", "- /a"));

        var sources = (await PrepareAsync(named, conflict, fallback)).Sources;

        Assert.Equal(["W3SVC3", null, "W3SVC9"], sources.Select(s => s.Attribution.Site));
        Assert.Equal([false, true, false], sources.Select(s => s.Attribution.HasSiteConflict));
    }

    [Fact]
    public async Task R1_direct_site_folder_wins_over_the_folder_rule()
    {
        var direct = Write("W3SVC9/a.log", Log("s-sitename cs-uri-stem", "- /a"));
        var other = Write("other/a.log", Log("s-sitename cs-uri-stem", "- /a"));
        var named = Write("W3SVC8/a.log", Log("s-sitename cs-uri-stem", "W3SVC3 /a"));
        string[] paths = [direct, other, named];
        await Rules.SaveAsync(new([.. paths.Select(p => new FolderRule(Path.GetDirectoryName(p)!, null, null, "OTHER-SITE"))], []), default);

        var preparation = await PrepareAsync(paths);
        var imported = await ImportAsync(Request(preparation));

        string[] expected = ["W3SVC9", "OTHER-SITE", "W3SVC3"];
        Assert.Equal(expected, preparation.Sources.Select(s => s.Attribution.Site));
        Assert.Equal(expected, imported.Session.Sources.Select(s => s.Attribution.Site));
        Assert.Empty(imported.ChangedSources);
    }

    [Fact]
    public async Task Host_conflict_is_not_hidden_by_weaker_evidence()
    {
        var path = Write("a.log", Log("s-computername cs-uri-stem", "WEB01 /a", "WEB02 /b"));
        await Rules.SaveAsync(new([new(Logs, "Production", "RULE01", null)], []), default);

        var source = Assert.Single((await PrepareAsync(path)).Sources);

        Assert.Equal(new("Production", null, null, HostEvidence.None, HasConflict: true), source.Attribution);
    }

    [Fact]
    public async Task Server_ip_maps_hosts_ignoring_loopback_and_flags_conflicts()
    {
        var rules = new SourceRules([], [new("192.0.2.10", "WEB01"), new("192.0.2.11", "web01"), new("192.0.2.12", "WEB02")]);
        var same = await SeenAsync(rules, "s-ip", "127.0.0.1", "192.0.2.10", "::1", "192.0.2.11");
        var mixed = await SeenAsync(rules, "s-ip", "192.0.2.10", "192.0.2.12");

        Assert.Equal(("WEB01", HostEvidence.ServerIpMap), Host(@"D:\a.log", same, rules));
        Assert.True(AttributionResolver.Resolve(Source(@"D:\a.log"), mixed, rules).HasConflict);
    }

    [Fact]
    public async Task Preview_is_bounded_and_ignores_a_cut_off_row()
    {
        // 每列約 4 KB，預覽在 256 KB 處截斷，截斷列的主機名稱不完整。
        var filler = new string('x', 4000);
        var path = Write("a.log", Log("cs-uri-stem s-computername", Enumerable.Repeat($"/{filler} WEBSERVER-WITH-LONG-NAME-01", 150)));
        for (var extra = 0; extra < 40; extra++)
        {
            File.WriteAllText(path, $"#{new string('-', extra)}\n" + Log("cs-uri-stem s-computername",
                Enumerable.Repeat($"/{filler} WEBSERVER-WITH-LONG-NAME-01", 150)));
            var source = Assert.Single((await PrepareAsync(path)).Sources);
            Assert.Equal(("WEBSERVER-WITH-LONG-NAME-01", false), (source.Attribution.Host, source.Attribution.HasConflict));
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task Unreadable_rules_do_not_block_preparation(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RulesPath)!);
        File.WriteAllText(RulesPath, content);

        var result = await PrepareAsync(WriteSamples());

        Assert.True(result.RulesUnavailable);
        Assert.Equal(2, result.Sources.Count);

        // 下一次儲存會保留損壞的原檔並恢復功能。
        await Rules.SaveAsync(new([new(Logs, null, "WEB01", null)], []), default);
        Assert.Equal(content, File.ReadAllText(RulesPath + ".bak"));
        Assert.False((await PrepareAsync(Logs)).RulesUnavailable);
    }

    private static LogSource Source(string path) => new(1, 0, "u_ex.log", path, path, SourceAttribution.Unknown);

    private static (string?, HostEvidence) Host(string path, SourceObserver seen, SourceRules rules)
    {
        var result = AttributionResolver.Resolve(Source(path), seen, rules);
        return (result.Host, result.Evidence);
    }

    private async Task<SourceObserver> SeenAsync(SourceRules rules, string fields, params string[] rows)
    {
        var seen = new SourceObserver(rules);
        await foreach (var result in new W3c.W3cLogParser().ParseFileAsync(Write("seen.log", Log(fields, rows))))
        {
            seen.Add(Assert.IsType<W3c.W3cLogEntry>(result));
        }

        return seen;
    }

    /// <summary>Windows 使用不需權限的目錄連接點。</summary>
    private static async Task CreateLinkAsync(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        await process.WaitForExitAsync();
        Assert.True(Directory.Exists(link));
    }
}
