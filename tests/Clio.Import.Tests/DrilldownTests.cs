using Clio.Application;
using Clio.Application.Tests;
using Clio.Presentation;
using Clio.Storage.Tests;

namespace Clio.Import.Tests;

/// <summary>003E：由實際檔案匯入，從分析回查請求再返回。</summary>
public sealed class DrilldownTests : ImportFixture
{
    private readonly FakePicker _picker = new();
    private GatedQueries _queries = null!;
    private GatedAnalysis _gated = null!;
    private ShellViewModel _shell = null!;

    private ExplorerViewModel Explorer => _shell.Explorer!;

    private AnalysisViewModel Analysis => Explorer.Analysis!;

    private async Task ImportAsync(IReadOnlyList<string> paths)
    {
        if (_shell is null)
        {
            _queries = new(Store);
            _gated = new(Store);
            _shell = new(_picker, Preparer(), Importer(), _queries, TimeZoneInfo.Utc, Hooked, Rules, _gated);
        }

        _picker.Next = paths;
        _shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => _shell.Phase == ShellPhase.Prepared);
        foreach (var (row, i) in _shell.Preparation!.Rows.Select((r, i) => (r, i)))
        {
            (row.Environment, row.Host, row.Site) = (i == 2 ? "測試" : "正式", i == 1 ? "WEB02" : "WEB01", "商城");
        }

        _shell.StartImportCommand.Execute();
        await UiThread.Until(() => _shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
    }

    private Task Analyzed() => UiThread.Until(() => Analysis is { IsLoading: false, Summary.IsReady: true, Trend.IsReady: true, Groups.Panel.IsReady: true });

    private Task Loaded() => UiThread.Until(() => !Explorer.IsLoading);

    private string Rows() => string.Join(" ", Explorer.Requests.Select(r => $"{r.Source}:{r.Line}/{r.Status}/{r.Duration}"));

    /// <summary>樣本 T 第二分鐘，只看 5xx。</summary>
    private async Task SecondMinuteErrorsAsync()
    {
        Explorer.Tab = ExplorerTab.Analysis;
        await Analyzed();
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        Analysis.OnlyServerErrorsCommand.Execute();
        await Analyzed();
    }

    private async Task ApplyGroupAsync(string name)
    {
        await Analyzed();
        Analysis.Groups.Selected = Analysis.Groups.Rows.Single(r => r.Name == name);
        Analysis.ApplyGroupCommand.Execute();
        await Analyzed();
    }

    [Fact]
    public Task E1_from_the_second_minute_to_the_rows_and_back() => UiThread.Run(async () =>
    {
        await ImportAsync(SampleT.Write(Logs));
        await SecondMinuteErrorsAsync();
        Analysis.Groups.IsByUri = true;
        await ApplyGroupAsync("/pay");
        Analysis.Groups.IsByHost = true;
        await Analyzed();
        Analysis.Groups.Selected = Analysis.Groups.Rows[1];
        var before = State();

        Analysis.ViewMatchesCommand.Execute();
        await Loaded();
        Assert.Equal(("A.log:3/503/900 B.log:2/500/300", "2", "1–2 / 2 筆"), (Rows(), Explorer.RequestCountText, Explorer.RangeText));
        Explorer.SelectedRequest = Explorer.Requests[1];
        Explorer.OpenDetailCommand.Execute();
        await UiThread.Until(() => Explorer.Detail!.Content is not null);
        Assert.Equal("正式｜WEB02｜手動指定｜商城｜B.log｜第 2 行", string.Join("｜", Explorer.Detail!.Row.Location.Select(l => l.Value)));
        Explorer.CloseDetailCommand.Execute();
        Assert.Same(Explorer.Requests[1], Explorer.SelectedRequest);

        Explorer.ReturnToAnalysisCommand.Execute();
        Assert.Equal(before, State());
        await ApplyGroupAsync("正式 / WEB02");
        Analysis.ViewMatchesCommand.Execute();
        await Loaded();
        Assert.Equal("B.log:2/500/300", Rows());

        (string, string, string, int, string, string) State() => (Analysis.UriTag, Analysis.StatusTag, Analysis.PeriodTag, Analysis.Groups.PageNumber,
            Analysis.Groups.SelectedName, string.Join("；", Analysis.Groups.Rows));
    });

    [Fact]
    public Task E2_same_time_rows_keep_source_and_line_order_to_the_last_page() => UiThread.Run(async () =>
    {
        // 三個檔案各 200 筆，全部同一時間。每四筆有三筆 500，共 450 筆符合。
        string[] names = ["b.log", "a.log", "c.log"];
        await ImportAsync([.. names.Select(n => Write(n, Log("date time cs-uri-stem sc-status",
            Enumerable.Range(0, 200).Select(i => $"2026-08-01 10:00:00 /p {(i % 4 == 0 ? 200 : 500)}"))))]);
        var order = Explorer.Requests.Select(r => r.Source).First();
        Explorer.Tab = ExplorerTab.Analysis;
        await Analyzed();
        Analysis.OnlyServerErrorsCommand.Execute();
        await Analyzed();
        Analysis.ViewMatchesCommand.Execute();
        await Loaded();
        Assert.Equal((Analysis.SummaryItems[0].Value, "1 / 3", "1–200 / 450 筆"), (Explorer.RequestCountText, Explorer.PageText, Explorer.RangeText));

        var seen = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            seen.AddRange(Explorer.Requests.Select(r => $"{r.Source}:{r.Line}"));
            Explorer.SelectedRequest = Explorer.Requests[^1];
            Explorer.OpenDetailCommand.Execute();
            if (page < 3)
            {
                Explorer.NextPageCommand.Execute();
                Assert.Equal((null, null), (Explorer.Detail, Explorer.SelectedRequest));
                await Loaded();
            }
        }

        Assert.Equal((50, "401–450 / 450 筆", false), (Explorer.Requests.Count, Explorer.RangeText, Explorer.NextPageCommand.CanExecute()));
        Assert.Equal(order, seen[0].Split(':')[0]);
        // 每個來源連續出現，行號遞增，沒有遺漏或重複。
        var bySource = seen.Select(s => s.Split(':')).GroupBy(s => s[0]).ToList();
        Assert.Equal(names.Order(), bySource.Select(g => g.Key).Order());
        Assert.Equal(seen, bySource.SelectMany(g => g.Select(s => $"{s[0]}:{s[1]}")));
        Assert.All(bySource, g => Assert.Equal(Enumerable.Range(0, 200).Where(i => i % 4 != 0).Select(i => $"{i + 2}"), g.Select(s => s[1])));

        Explorer.PreviousPageCommand.Execute();
        await Loaded();
        Analysis.RemoveStatusCommand.Execute();
        await Loaded();
        Assert.Equal(("600", "1 / 3"), (Explorer.RequestCountText, Explorer.PageText));
    });

    [Fact]
    public Task E2_issues_follow_sources_and_clearing_restores_the_plain_list() => UiThread.Run(async () =>
    {
        await ImportAsync(SampleT.Write(Logs));
        var plain = Rows();
        await SecondMinuteErrorsAsync();
        Explorer.Tab = ExplorerTab.Issues;
        await Loaded();
        Assert.Equal(("A.log", "6", "2"), (Explorer.Issues.Single().Source, Explorer.Issues.Single().Line, Explorer.RequestCountText));

        // 只留 B。
        Explorer.Selection.Root.Children[0].Children[0].ToggleCommand.Execute();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        await Loaded();
        await UiThread.Until(() => Explorer.RequestCountText != "…");
        Assert.Equal((0, 0, "1"), (Explorer.IssueCount, Explorer.Issues.Count, Explorer.RequestCountText));

        Explorer.Selection.ClearFilterCommand.Execute();
        Explorer.Tab = ExplorerTab.Requests;
        Analysis.ClearConditionsCommand.Execute();
        await Loaded();
        Assert.Equal((plain, "8", false), (Rows(), Explorer.RequestCountText, Explorer.ShowsConditions));
    });

    [Fact]
    public Task E3_late_replies_and_import_outcomes_keep_or_clear_the_investigation() => UiThread.Run(async () =>
    {
        var paths = SampleT.Write(Logs);
        await ImportAsync(paths);
        await SecondMinuteErrorsAsync();
        Analysis.ViewMatchesCommand.Execute();
        await Loaded();

        // 統計、清單與明細都還沒回應時切換來源。
        var late = new TaskCompletionSource();
        _queries.BeforeDetail = _ => late.Task;
        Explorer.SelectedRequest = Explorer.Requests[0];
        Explorer.OpenDetailCommand.Execute();
        _gated.Before = _gated.BeforeMatches = () => late.Task;
        Explorer.ReturnToAnalysisCommand.Execute();
        Analysis.RemoveStatusCommand.Execute();
        Analysis.ViewMatchesCommand.Execute();
        _gated.Before = _gated.BeforeMatches = null;
        Explorer.Selection.Root.Children[0].Children[1].ToggleCommand.Execute();
        await Loaded();
        Assert.Equal("A.log:3/503/900 A.log:4/200/100", Rows());
        late.SetResult();
        await UiThread.Until(() => _queries.Pending == 0);
        await Task.Delay(100);
        Assert.Equal(("A.log:3/503/900 A.log:4/200/100", "2", null), (Rows(), Explorer.RequestCountText, Explorer.Detail));
        Explorer.ReturnToAnalysisCommand.Execute();
        await Analyzed();
        Assert.Equal(("2", "50.00%"), (Analysis.SummaryItems[0].Value, Analysis.SummaryItems[1].Value));
        Analysis.ViewMatchesCommand.Execute();
        await Loaded();

        // 取消與失敗都保留原調查，舊資料仍可查詢。
        var (old, before) = (Explorer, (Rows(), Analysis.PeriodTag));
        Hooked.BeforeWrite = _ =>
        {
            _shell.CancelImportCommand.Execute();
            return Task.CompletedTask;
        };
        await ImportAsync(paths);
        await KeptAsync("匯入已取消");
        Hooked.BeforeWrite = _ => throw new StorageException(ImportFailureReason.StorageFailure, "x");
        await ImportAsync(paths);
        await KeptAsync(null);
        Hooked.BeforeWrite = null;

        // 成功發布另一批，來源編號相同，舊查詢此時才回應。
        late = new();
        _gated.BeforeMatches = () => late.Task;
        Explorer.Selection.ClearFilterCommand.Execute();
        _gated.BeforeMatches = null;
        string[] others = [Write("other/A.log", Log("date time cs-uri-stem sc-status time-taken", "2026-08-02 10:01:00 /new 500 7")), Write("other/B.log", Log("cs-uri-stem", "/new"))];
        await ImportAsync(others);
        late.SetResult();
        await Task.Delay(100);
        Assert.NotSame(old, Explorer);
        Assert.Equal(("A.log:2/500/7", "2", false, false), (Rows().Split(' ')[0], Explorer.RequestCountText, Explorer.ShowsConditions, Analysis.HasConditions));
        Assert.False(Analysis.BackCommand.CanExecute());
        await UiThread.Until(() => Directory.GetDirectories(Sessions).Length == 1);

        Explorer.Tab = ExplorerTab.Analysis;
        Assert.Empty(await _shell.ShutDownAsync());
        AssertReleased([.. paths, .. others]);
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));

        async Task KeptAsync(string? title)
        {
            Assert.NotNull(_shell.Notice);
            Assert.Equal(title ?? _shell.Notice.Title, _shell.Notice.Title);
            Assert.Same(old, Explorer);
            Assert.Equal(before, (Rows(), Analysis.PeriodTag));
            Explorer.ReturnToAnalysisCommand.Execute();
            Analysis.ViewMatchesCommand.Execute();
            await Loaded();
            Assert.Equal(before, (Rows(), Analysis.PeriodTag));
        }
    });

    [Fact]
    public Task E3_masked_values_stay_masked_in_matches() => UiThread.Run(async () =>
    {
        await ImportAsync([Write("secret.log", SampleLogs.Sensitive)]);
        var (path, count) = (Explorer.Requests[0].Path, Explorer.Requests.Count);
        Explorer.Tab = ExplorerTab.Analysis;
        await Analyzed();
        Analysis.UriText = path;
        Analysis.ApplyCommand.Execute();
        Analysis.ViewMatchesCommand.Execute();
        await Loaded();
        Assert.Equal((count, path), (Explorer.Requests.Count, Explorer.Requests[0].Path));
        Explorer.SelectedRequest = Explorer.Requests[0];
        Explorer.OpenDetailCommand.Execute();
        await UiThread.Until(() => Explorer.Detail!.Content is not null);
        var content = (RequestDetailContent)Explorer.Detail!.Content!;
        Assert.Contains(content.Fields, f => f.Value.Contains("••••"));
    });
}
