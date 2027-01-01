using Clio.Application;
using Clio.Presentation;
using Clio.Storage.Tests;

namespace Clio.Import.Tests;

/// <summary>002E：由實際檔案匯入，再從清單回查單筆明細與來源。</summary>
public sealed class DetailTests : ImportFixture
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

    private readonly FakePicker _picker = new();
    private GatedQueries _queries = null!;

    private ShellViewModel Shell()
    {
        _queries = new(Store);
        return new(_picker, Preparer(), Importer(), _queries, Taipei, Hooked, Rules);
    }

    private async Task PrepareAsync(ShellViewModel shell, params string[] paths)
    {
        _picker.Next = paths;
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
    }

    private static async Task StartAsync(ShellViewModel shell)
    {
        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
    }

    private async Task<ExplorerViewModel> ImportAsync(ShellViewModel shell, params string[] paths)
    {
        await PrepareAsync(shell, paths);
        await StartAsync(shell);
        return shell.Explorer!;
    }

    private static Task Loaded(ExplorerViewModel explorer) => UiThread.Until(() => !explorer.IsLoading);

    private static async Task ShowIssues(ExplorerViewModel explorer)
    {
        explorer.Tab = ExplorerTab.Issues;
        await Loaded(explorer);
    }

    /// <summary>選取並開啟一筆請求，等到明細載入。</summary>
    private static async Task<RequestDetailContent> OpenAsync(ExplorerViewModel explorer, RequestRowViewModel row)
    {
        explorer.SelectedRequest = row;
        explorer.OpenDetailCommand.Execute();
        await UiThread.Until(() => explorer.Detail!.Content is not null);
        return Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);
    }

    private static IssueRowViewModel OpenIssue(ExplorerViewModel explorer, IssueRowViewModel row)
    {
        explorer.SelectedIssue = row;
        explorer.OpenDetailCommand.Execute();
        return Assert.IsType<IssueRowViewModel>(explorer.Detail!.Content);
    }

    private static string Value(IEnumerable<FieldLine> lines, string name) => lines.Single(l => l.Name == name).Value;

    /// <summary>環境、主機、辨識依據、站台、來源檔案、原始行號。</summary>
    private static string Place(RowViewModel row) => string.Join("｜", row.Location.Select(l => l.Value));

    [Fact]
    public Task E1_a_line_5_shows_the_failure_and_line_6_is_only_an_issue() => UiThread.Run(async () =>
    {
        var explorer = await ImportAsync(Shell(), WriteSamples());
        var row = Assert.Single(explorer.Requests, r => r is { Source: "A.log", Line: "5" });
        var detail = await OpenAsync(explorer, row);

        Assert.Equal(("503", "/orders", StatusTone.ServerError), (detail.Row.Status, detail.Row.Path, detail.Row.Tone));
        Assert.Equal("503", Value(detail.Facts, "HTTP 狀態"));
        foreach (var missing in new[] { "時間", "方法", "耗時", "子狀態", "Win32 狀態", "用戶端 IP", "送出", "接收" })
        {
            Assert.Equal("未記錄", Value(detail.Facts, missing));
        }

        Assert.Equal("未指定環境｜未指定主機｜無法辨識｜未指定站台｜A.log｜第 5 行", Place(detail.Row));
        // 欄位順序、缺值記號與遮罩分別保留。
        Assert.Equal([new("sc-status", "503"), new("cs-uri-stem", "/orders"), new("time-taken", "-"), new("x-trace", "••••")], detail.Fields);

        Assert.DoesNotContain(explorer.Requests, r => r is { Source: "A.log", Line: "6" });
        await ShowIssues(explorer);
        var issue = OpenIssue(explorer, Assert.Single(explorer.Issues, i => i.Source == "A.log"));
        Assert.Equal(("6", "欄位數量不符"), (issue.Line, issue.Problem));
    });

    [Fact]
    public Task E2_b_keeps_format_issues_apart_from_the_http_500() => UiThread.Run(async () =>
    {
        var explorer = await ImportAsync(Shell(), WriteSamples());
        explorer.Selection.Root.Children[0].Children[0].Children[0].Children[0].ToggleCommand.Execute();
        await ShowIssues(explorer);
        Assert.Equal([("1", "缺少欄位定義", "未指定"), ("3", "數值格式錯誤", "time-taken")],
            explorer.Issues.Select(i => (i.Line, i.Problem, i.Field)));
        foreach (var row in explorer.Issues)
        {
            var issue = OpenIssue(explorer, row);
            Assert.Equal($"未指定環境｜未指定主機｜無法辨識｜未指定站台｜B.log｜第 {row.Line} 行", Place(issue));
            var text = $"{issue.Problem} {issue.Explanation} {issue.Field} {issue.AccessibleName}";
            Assert.DoesNotContain("/orphan", text);
            Assert.DoesNotContain("/cart", text);
            Assert.DoesNotContain("bad", text);
        }

        explorer.Tab = ExplorerTab.Requests;
        await Loaded(explorer);
        var detail = await OpenAsync(explorer, Assert.Single(explorer.Requests));
        Assert.Equal(("4", "500", "/cart", "12 ms"), (detail.Row.Line, detail.Row.Status, detail.Row.Path, Value(detail.Facts, "耗時")));
    });

    [Fact]
    public Task E3_sensitive_values_never_reach_any_text() => UiThread.Run(async () =>
    {
        var explorer = await ImportAsync(Shell(), Write("secret.log", SampleLogs.Sensitive));
        Assert.Equal((1, 5), (explorer.RequestCount, explorer.IssueCount));
        var detail = await OpenAsync(explorer, explorer.Requests[0]);
        Assert.Equal("/a%20b/%2e", detail.Row.Path);
        Assert.Equal("/a%20b/%2e", Value(detail.Fields, "cs-uri-stem"));
        foreach (var name in new[] { "cs-uri-query", "cs(Cookie)", "cs(Authorization)", "cs-username", "x-custom" })
        {
            Assert.Equal("••••", Value(detail.Fields, name));
        }

        var texts = new List<string> { detail.Row.AccessibleName };
        texts.AddRange(detail.Facts.Concat(detail.Fields).Concat(detail.Row.Location).Select(l => l.ToString()));
        await ShowIssues(explorer);
        Assert.Equal(["3", "4", "5", "6", "7"], explorer.Issues.Select(i => i.Line));
        texts.AddRange(explorer.Issues.SelectMany(i => new[] { i.AccessibleName, i.Problem, i.Explanation, i.Field }));
        Assert.All(texts, t => Assert.DoesNotContain(SampleLogs.Secret, t));
    });

    [Fact]
    public Task E4_the_last_selected_row_wins_over_a_late_first_reply() => UiThread.Run(async () =>
    {
        var explorer = await ImportAsync(Shell(), WriteSamples());
        var late = new TaskCompletionSource();
        _queries.BeforeDetail = key => key.LineNumber == 3 ? late.Task : Task.CompletedTask;
        explorer.SelectedRequest = explorer.Requests.Single(r => r.Line == "3");
        explorer.OpenDetailCommand.Execute();
        var detail = await OpenAsync(explorer, explorer.Requests.Single(r => r.Line == "5"));
        await ReplyAsync(late);

        Assert.Same(detail, explorer.Detail!.Content);
        Assert.Equal(("5", "503"), (explorer.Detail.Row.Line, detail.Row.Status));
    });

    [Theory]
    [InlineData("tab")]
    [InlineData("source")]
    [InlineData("page")]
    [InlineData("close")]
    [InlineData("session")]
    public Task E4_a_late_reply_never_restores_a_closed_detail(string change) => UiThread.Run(async () =>
    {
        var shell = Shell();
        var paging = Write("Paging.log", Log("sc-status cs-uri-stem", Enumerable.Range(1, 401).Select(n => $"200 /item/{n}")));
        var explorer = await ImportAsync(shell, [.. WriteSamples(), paging]);
        var late = new TaskCompletionSource();
        _queries.BeforeDetail = _ => late.Task;
        explorer.SelectedRequest = explorer.Requests[1];
        explorer.OpenDetailCommand.Execute();
        var old = explorer.Detail!;
        switch (change)
        {
            case "tab":
                explorer.Tab = ExplorerTab.Issues;
                break;
            case "source":
                explorer.Selection.Root.Children[0].Children[0].Children[0].Children[1].ToggleCommand.Execute();
                break;
            case "page":
                explorer.NextPageCommand.Execute();
                break;
            case "close":
                explorer.CloseDetailCommand.Execute();
                break;
            case "session":
                await ImportAsync(shell, WriteSamples());
                break;
        }

        await ReplyAsync(late);
        await Loaded(shell.Explorer!);
        Assert.Null(explorer.Detail);
        Assert.Null(shell.Explorer!.Detail);
        Assert.Null(old.Content);
        // 關閉明細保留原列，其餘變更後目前的清單都沒有選取。
        Assert.Equal(change == "close", shell.Explorer.SelectedRequest is not null);
    });

    /// <summary>放行延後的回應，並等它送達。</summary>
    private async Task ReplyAsync(TaskCompletionSource late)
    {
        late.SetResult();
        await UiThread.Until(() => _queries.Pending == 0);
        await Task.Delay(20);
    }

    [Fact]
    public Task E6_failures_trace_back_to_their_own_host_site_file_and_line() => UiThread.Run(async () =>
    {
        // 以欄位、資料夾規則、IP 對照與手動值建立各來源的歸屬。
        var samples = SampleData.M();
        var paths = samples.Select(f => Write($"{f.Source.Id}/{f.Source.Attribution.Site ?? "other"}/{f.Source.DisplayName}", SampleLogs.Text(f))).ToArray();
        await Rules.SaveAsync(new(
            [.. samples.Zip(paths).Where(p => p.First.Source.Attribution.Environment is not null).Select(p => new FolderRule(
                Path.GetDirectoryName(p.Second)!, p.First.Source.Attribution.Environment,
                p.First.Source.Attribution.Evidence == HostEvidence.FolderRule ? p.First.Source.Attribution.Host : null, null))],
            [new(SampleLogs.ServerIp, "WEB02")]), default);
        var shell = Shell();
        await PrepareAsync(shell, paths);
        shell.Preparation!.Rows[2].Host = "WEB01";
        await StartAsync(shell);
        Assert.Null(shell.Notice);
        var explorer = shell.Explorer!;
        Assert.Equal((18, 4), (explorer.RequestCount, explorer.IssueCount));

        var root = explorer.Selection.Root;
        root.ToggleCommand.Execute();
        foreach (var host in root.Children.Single(n => n.Name == "Production").Children.Where(n => n.Name is "WEB01" or "WEB03"))
        {
            host.ToggleCommand.Execute();
        }

        await Loaded(explorer);
        Assert.Equal((12, 2), (explorer.RequestCount, explorer.IssueCount));
        var failed = await OpenAsync(explorer, Assert.Single(explorer.Requests, r => r.Status == "500"));
        Assert.Equal(("/api/orders", "POST", "1,824 ms"), (failed.Row.Path, failed.Row.Method, Value(failed.Facts, "耗時")));
        Assert.Equal("2026-08-01 14:32:10 UTC+08:00", Value(failed.Facts, "時間"));
        Assert.Equal("Production｜WEB03｜s-computername｜W3SVC1｜u_ex260801.log｜第 7 行", Place(failed.Row));

        // 同一秒、同檔名，來自另一台主機。
        var succeeded = await OpenAsync(explorer, Assert.Single(explorer.Requests, r => r.Path == "/api/orders/1042"));
        Assert.Equal(("200", failed.Row.Time), (succeeded.Row.Status, succeeded.Row.Time));
        Assert.Equal("Production｜WEB01｜s-computername｜W3SVC1｜u_ex260801.log｜第 6 行", Place(succeeded.Row));

        await ShowIssues(explorer);
        var issue = OpenIssue(explorer, Assert.Single(explorer.Issues, i => i.Host == "WEB03"));
        Assert.Equal("欄位數量不符", issue.Problem);
        Assert.Equal("Production｜WEB03｜s-computername｜W3SVC1｜u_ex260801.log｜第 6 行", Place(issue));

        explorer.Selection.ClearFilterCommand.Execute();
        explorer.Tab = ExplorerTab.Requests;
        await Loaded(explorer);
        foreach (var place in new[]
        {
            "Production｜WEB01｜資料夾規則｜W3SVC1｜u_ex260801_x.log｜第 5 行",
            "Production｜WEB01｜手動指定｜W3SVC2｜u_ex260801.log｜第 4 行",
            "Production｜WEB02｜IP 對照｜W3SVC1｜u_ex260801.log｜第 5 行",
            "Staging｜UAT01｜資料夾規則｜W3SVC1｜u_ex260801.log｜第 5 行",
            "未指定環境｜未指定主機｜無法辨識｜未指定站台｜backup.log｜第 3 行",
        })
        {
            Assert.Equal(place, Place((await OpenAsync(explorer, Assert.Single(explorer.Requests, r => Place(r) == place))).Row));
        }
    });

    [Fact]
    public Task E6_same_named_hosts_and_files_stay_apart() => UiThread.Run(async () =>
    {
        // 同檔名、同行號、同時間，只有路徑代號不同。
        string[] paths = [.. new[] { "prod", "prod copy", "staging", "unknown" }.Select(f =>
            Write($"{f}/u_ex260801.log", Log("date time cs-uri-stem sc-status", $"2026-08-01 06:00:00 /{f[..4]}{f.Length} 500")))];
        var shell = Shell();
        await PrepareAsync(shell, paths);
        foreach (var (row, environment) in shell.Preparation!.Rows.Take(3).Zip(["Production", "Production", "Staging"]))
        {
            (row.Environment, row.Host, row.Site) = (environment, "WEB01", "W3SVC1");
        }

        await StartAsync(shell);
        var explorer = shell.Explorer!;
        var places = new List<string>();
        foreach (var row in explorer.Requests)
        {
            var detail = await OpenAsync(explorer, row);
            Assert.Equal(row.Path, Value(detail.Fields, "cs-uri-stem"));
            places.Add($"{row.Path} {Place(detail.Row)}");
        }

        Assert.Equal(4, places.Distinct().Count());
        Assert.Equal(4, explorer.Requests.Select(Place).Distinct().Count());
        Assert.StartsWith("/stag7 Staging｜WEB01｜", places[2]);
        Assert.StartsWith("/unkn7 未指定環境｜未指定主機｜無法辨識｜未指定站台｜", places[3]);

        // 同站台的兩份同名檔各自勾選，明細的檔名與來源樹一致。
        var files = explorer.Selection.Root.Children.Single(n => n.Name == "Production").Children[0].Children[0].Children;
        Assert.Equal(2, files.Select(f => f.Name).Distinct().Count());
        explorer.Selection.Root.ToggleCommand.Execute();
        foreach (var (file, path) in files.Zip(["/prod4", "/prod9"]))
        {
            file.ToggleCommand.Execute();
            await Loaded(explorer);
            var detail = await OpenAsync(explorer, Assert.Single(explorer.Requests));
            Assert.Equal((path, file.Name), (detail.Row.Path, Value(detail.Row.Location, "來源檔案")));
            file.ToggleCommand.Execute();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task E7_a_canceled_second_import_changes_nothing(bool saveRules) => UiThread.Run(async () =>
    {
        var paging = Write("first/Paging.log", Log("sc-status cs-uri-stem", Enumerable.Range(1, 401).Select(n => $"200 /item/{n}")));
        var other = Write("other/a.log", A);
        var shell = Shell();
        await PrepareAsync(shell, paging, other);
        shell.Preparation!.Rows[0].Host = "WEB05";
        shell.Preparation.SaveRules = saveRules;
        await StartAsync(shell);
        var explorer = shell.Explorer!;
        explorer.Selection.Root.Children[0].Children.Single(h => h.Name == "未指定主機").ToggleCommand.Execute();
        explorer.NextPageCommand.Execute();
        await Loaded(explorer);
        var detail = await OpenAsync(explorer, explorer.Requests[49]);
        var before = State();
        Assert.Equal("未指定環境｜WEB05｜手動指定｜未指定站台｜Paging.log｜第 251 行", Place(detail.Row));

        // 第二次匯入修改主機並勾選儲存，仍在寫入第一批時取消。
        await PrepareAsync(shell, other);
        shell.Preparation!.Rows[0].Host = "WEB99";
        shell.Preparation.SaveRules = true;
        Hooked.BeforeWrite = _ =>
        {
            shell.CancelImportCommand.Execute();
            return Task.CompletedTask;
        };
        await StartAsync(shell);
        Assert.Equal("匯入已取消", shell.Notice!.Title);
        Assert.Same(explorer, shell.Explorer);
        Assert.Same(detail, explorer.Detail!.Content);
        Assert.Equal(before, State());

        // 舊資料庫仍可查詢另一筆明細。
        await OpenAsync(explorer, explorer.Requests[50]);

        Assert.Empty(await shell.ShutDownAsync());
        AssertReleased(paging, other);
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));
        var saved = await Rules.LoadAsync(default);
        Assert.Equal(saveRules ? [new(Path.GetDirectoryName(paging)!, null, "WEB05", null)] : [], saved.Folders);
        Assert.Empty(saved.ServerIps);
        Assert.Equal(saveRules, File.Exists(RulesPath));

        (string, int, string, string, string?) State() => (explorer.Selection.Scope.ToString(), explorer.PageNumber, explorer.RangeText,
            Place(explorer.Detail!.Row), explorer.SelectedRequest?.Line);
    });
}
