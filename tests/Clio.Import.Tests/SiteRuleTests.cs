using Clio.Application;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>002C 增補：主機與資料夾都符合時，採用已儲存的站台名稱。</summary>
public sealed class SiteRuleTests : ImportFixture
{
    private const string Label = "套用已儲存的規則";

    private static string FolderOf(string path) => Path.GetDirectoryName(path)!;

    private Task SaveAsync(params FolderRule[] rules) => Rules.SaveAsync(new(rules, []), default);

    private string WriteHost(string relative, string host) => Write(relative, Log("s-computername s-sitename cs-uri-stem", $"{host} - /a"));

    private async Task<(SourceAttribution Prepared, ImportOutcome.Completed Imported)> RunAsync(string path)
    {
        var preparation = await PrepareAsync(path);
        return (Assert.Single(preparation.Sources).Attribution, await ImportAsync(Request(preparation)));
    }

    /// <summary>準備與發布結果相同。</summary>
    private async Task AssertSiteAsync(string path, string? site, bool fromRule)
    {
        var (prepared, imported) = await RunAsync(path);
        Assert.Equal((site, fromRule), (prepared.Site, prepared.IsSiteFromRule));
        Assert.Equal(prepared, Assert.Single(imported.Session.Sources).Attribution);
        Assert.Empty(imported.ChangedSources);
    }

    [Theory]
    [InlineData("WEB01")]
    [InlineData("web01")]
    public async Task S1_same_host_and_folder_use_the_saved_site(string host)
    {
        var path = WriteHost("W3SVC9/a.log", host);
        await SaveAsync(new FolderRule(FolderOf(path).ToUpperInvariant(), null, "WEB01", "SHOP"));

        await AssertSiteAsync(path, "SHOP", fromRule: true);
    }

    [Fact]
    public async Task S2_other_hosts_folders_and_names_keep_the_original_order()
    {
        var saved = WriteHost("W3SVC9/a.log", "WEB01");
        await SaveAsync(new FolderRule(FolderOf(saved), null, "WEB01", "SHOP"));

        // 另一台主機、同檔名的其他資料夾、子資料夾。
        await AssertSiteAsync(WriteHost("W3SVC9/b.log", "WEB02"), "W3SVC9", fromRule: false);
        await AssertSiteAsync(WriteHost("W3SVC8/a.log", "WEB01"), "W3SVC8", fromRule: false);
        await AssertSiteAsync(WriteHost("W3SVC9/W3SVC7/a.log", "WEB01"), "W3SVC7", fromRule: false);

        // 主機只來自同一條規則。
        var ruleHost = WriteHost("W3SVC9/c.log", "-");
        Assert.Equal(("WEB01", HostEvidence.FolderRule), (await PrepareAsync(ruleHost)).Sources[0].Attribution is var a ? (a.Host, a.Evidence) : default);
        await AssertSiteAsync(ruleHost, "W3SVC9", fromRule: false);

        // 關閉自動辨識時主機未指定。
        var off = await Preparer().PrepareAsync(new([saved], DetectHosts: false), default);
        Assert.Equal("W3SVC9", off.Sources[0].Attribution.Site);
        Assert.Equal("W3SVC9", (await ImportAsync(Request(off))).Session.Sources[0].Attribution.Site);
    }

    [Fact]
    public async Task S2_ip_mapping_is_independent_evidence_even_when_the_rule_names_the_host()
    {
        var path = Write("W3SVC9/a.log", Log("s-ip cs-uri-stem", "192.0.2.10 /a"));
        var rule = new FolderRule(FolderOf(path), null, "WEB01", "SHOP");

        await Rules.SaveAsync(new([rule], [new("192.0.2.10", "web01")]), default);
        await AssertSiteAsync(path, "SHOP", fromRule: true);

        await Rules.SaveAsync(new([rule], [new("192.0.2.10", "WEB02")]), default);
        await AssertSiteAsync(path, "W3SVC9", fromRule: false);
    }

    [Fact]
    public async Task S3_site_field_and_its_conflict_win_over_the_rule()
    {
        var named = Write("W3SVC9/a.log", Log("s-computername s-sitename", "WEB01 W3SVC3"));
        var conflict = Write("W3SVC9/b.log", Log("s-computername s-sitename", "WEB01 W3SVC3", "WEB01 W3SVC4"));
        await SaveAsync(new FolderRule(FolderOf(named), null, "WEB01", "SHOP"));

        await AssertSiteAsync(named, "W3SVC3", fromRule: false);
        await AssertSiteAsync(conflict, null, fromRule: false);
        Assert.True((await PrepareAsync(conflict)).Sources[0].Attribution.HasSiteConflict);
    }

    [Fact]
    public async Task S3_rules_without_a_site_or_contradicting_each_other_are_not_used()
    {
        var path = WriteHost("W3SVC9/a.log", "WEB01");
        var folder = FolderOf(path);

        await SaveAsync(new FolderRule(folder, null, "WEB01", null));
        await AssertSiteAsync(path, "W3SVC9", fromRule: false);
        await SaveAsync(new FolderRule(folder, null, "WEB01", " "));
        await AssertSiteAsync(path, "W3SVC9", fromRule: false);

        // 正常儲存時每個資料夾只有一條，手動編輯的規則檔可能有多條。
        await SaveAsync(new(folder, null, "WEB01", "SHOP"), new(folder, null, "WEB01", "CART"));
        await AssertSiteAsync(path, "W3SVC9", fromRule: false);
        await SaveAsync(new(folder, null, "WEB01", "SHOP"), new(folder, null, "WEB02", "CART"));
        await AssertSiteAsync(path, "SHOP", fromRule: true);
    }

    [Theory]
    [InlineData("WEB02 -", null, "W3SVC9", "主機名稱衝突，目前未指定主機；站台改為 W3SVC9")]
    [InlineData("WEB01 W3SVC5", "WEB01", "W3SVC5", "站台改為 W3SVC5")]
    [InlineData("WEB01 SHOP", "WEB01", "SHOP", "站台不再套用已儲存的規則，名稱相同")]
    public Task S4_full_file_withdraws_the_rule_and_reports_it(string last, string? host, string site, string change) => UiThread.Run(async () =>
    {
        var path = Write("W3SVC9/a.log", Log("s-computername s-sitename", [.. Enumerable.Repeat("WEB01 -", 300), last]));
        await SaveAsync(new FolderRule(FolderOf(path), null, "WEB01", "SHOP"));
        var shell = Shell(path);
        await OpenAsync(shell);
        var row = Assert.Single(shell.Preparation!.Rows);
        Assert.Equal("SHOP", row.Site);
        Assert.Contains(Label, row.Evidence);

        await StartAsync(shell);

        Assert.Equal($"{path}：{change}", Assert.Single(shell.Notice!.Details!));
        var location = shell.Explorer!.Requests[0].Location;
        Assert.Contains(new("站台", site), location);
        Assert.Contains(new("主機", host ?? "未指定主機"), location);
        Assert.DoesNotContain(Label, location.Single(l => l.Name == "辨識依據").Value);
    });

    [Fact]
    public async Task S4_host_found_only_in_the_full_file_applies_the_rule_and_reports_it()
    {
        var path = Write("W3SVC9/a.log", Log("s-computername s-sitename", [.. Enumerable.Repeat("- -", 300), "WEB01 -"]));
        await SaveAsync(new FolderRule(FolderOf(path), null, "WEB01", "SHOP"));

        var (prepared, imported) = await RunAsync(path);

        Assert.Equal(("W3SVC9", false), (prepared.Site, prepared.IsSiteFromRule));
        Assert.Equal(new(null, "WEB01", "SHOP", HostEvidence.ComputerName, IsSiteFromRule: true), imported.Session.Sources[0].Attribution);
        Assert.Equal([1], imported.ChangedSources);
    }

    [Fact]
    public Task S1_S3_manual_edits_decide_again_and_manual_sites_win() => UiThread.Run(async () =>
    {
        var path = Write("W3SVC9/a.log", Log("cs-uri-stem", "/a"));
        var shell = Shell(path);

        // 第一次匯入時手動命名並儲存，走完整的儲存流程。
        await OpenAsync(shell);
        shell.Preparation!.Rows[0].Host = "WEB01";
        shell.Preparation.Rows[0].Site = "SHOP";
        shell.Preparation.SaveRules = true;
        await StartAsync(shell);

        // 規則提供的主機不算確認，手動輸入後才符合。
        await OpenAsync(shell);
        var row = shell.Preparation!.Rows[0];
        Assert.Equal(("WEB01", "W3SVC9", "資料夾規則"), (row.Host, row.Site, row.Evidence));
        row.Host = "WEB02";
        Assert.Equal("W3SVC9", row.Site);
        row.Host = "";
        Assert.Equal("W3SVC9", row.Site);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        row.Host = "web01";
        Assert.Equal(("SHOP", "手動指定，站台" + Label), (row.Site, row.Evidence));
        Assert.Contains("Site", changed);
        Assert.Contains("Evidence", changed);
        await StartAsync(shell);
        Assert.Null(shell.Notice);
        Assert.Contains(new("站台", "SHOP"), shell.Explorer!.Requests[0].Location);
        Assert.Contains(new("辨識依據", "手動指定，站台" + Label), shell.Explorer.Requests[0].Location);

        // 手動站台與清空優先。
        foreach (var (site, shown) in new[] { ("CART", "CART"), ("", "未指定站台") })
        {
            await OpenAsync(shell);
            row = shell.Preparation!.Rows[0];
            row.Host = "WEB01";
            row.Site = site;
            Assert.Equal((site, "手動指定"), (row.Site, row.Evidence));
            await StartAsync(shell);
            Assert.Null(shell.Notice);
            Assert.Contains(new("站台", shown), shell.Explorer!.Requests[0].Location);
            Assert.Contains(new("辨識依據", "手動指定"), shell.Explorer.Requests[0].Location);
        }
    });

    [Fact]
    public async Task S5_existing_rule_files_are_still_read()
    {
        var path = WriteHost("W3SVC9/a.log", "WEB01");
        Directory.CreateDirectory(FolderOf(RulesPath));
        // PR #7 寫出的格式。
        File.WriteAllText(RulesPath, $$"""
            {
              "Folders": [
                {
                  "Folder": {{System.Text.Json.JsonSerializer.Serialize(FolderOf(path))}},
                  "Environment": "Production",
                  "Host": "WEB01",
                  "Site": "SHOP"
                }
              ],
              "ServerIps": []
            }
            """);

        Assert.False((await PrepareAsync(path)).RulesUnavailable);
        await AssertSiteAsync(path, "SHOP", fromRule: true);
    }

    private ShellViewModel Shell(string path) => new(
        new FakePicker { Next = [path] }, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules);

    private static async Task OpenAsync(ShellViewModel shell)
    {
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell is { CanOpen: true, Phase: ShellPhase.Prepared });
    }

    private static async Task StartAsync(ShellViewModel shell)
    {
        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell is { IsBusy: false, Explorer: null or { IsLoading: false } });
        Assert.Equal(ShellPhase.Results, shell.Phase);
    }
}
