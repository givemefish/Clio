using Clio.Application;
using Clio.Presentation;
using Clio.Storage.Tests;

namespace Clio.Import.Tests;

/// <summary>002D 接上 002C：由實際檔案匯入，再操作清單。</summary>
public sealed class ExplorerTests : ImportFixture
{
    private readonly FakePicker _picker = new();

    [Fact]
    public Task D1_paging_from_a_real_file() => UiThread.Run(async () =>
    {
        var path = Write("Paging.log", "#Fields: sc-status cs-uri-stem\n"
            + string.Join('\n', Enumerable.Range(1, 401).Select(n => $"200 /item/{n}")));
        var explorer = await ImportAsync([path]);
        var pages = new List<int>();
        var seen = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            pages.Add(explorer.Requests.Count);
            seen.AddRange(explorer.Requests.Select(r => r.Path));
            explorer.NextPageCommand.Execute();
            await Loaded(explorer);
        }

        Assert.Equal([200, 200, 1], pages);
        Assert.Equal(Enumerable.Range(1, 401).Select(n => $"/item/{n}"), seen);
        Assert.Equal("402", Assert.Single(explorer.Requests).Line);
    });

    [Fact]
    public Task D2_D4_real_samples_switch_sources_tabs_and_time_zone() => UiThread.Run(async () =>
    {
        var explorer = await ImportAsync(WriteSamples());
        Assert.Equal((4, 3), (explorer.RequestCount, explorer.IssueCount));
        Assert.Equal(("2026-08-01 22:00:00", "0"), (explorer.Requests[0].Time, explorer.Requests[0].Duration));
        Assert.Equal(("未記錄", "未記錄"), (explorer.Requests[1].Time, explorer.Requests[1].Duration));
        explorer.TimeZone.SelectedIndex = 1;
        Assert.Equal("2026-08-01 14:00:00", explorer.Requests[0].Time);

        explorer.Selection.Root.Children[0].Children[0].Children[0].Children[0].ToggleCommand.Execute();
        explorer.Tab = ExplorerTab.Issues;
        await Loaded(explorer);
        Assert.Equal((1, 2), (explorer.RequestCount, explorer.IssueCount));
        Assert.Equal(["1", "3"], explorer.Issues.Select(i => i.Line));
    });

    [Fact]
    public Task D6_D7_real_multi_host_files_merge_by_time() => UiThread.Run(async () =>
    {
        var samples = SampleData.M();
        var paths = samples.Select(f => Write($"{f.Source.Id}/{f.Source.DisplayName}", Text(f))).ToArray();
        var explorer = await ImportAsync(paths, rows =>
        {
            foreach (var (row, file) in rows.Zip(samples))
            {
                row.Environment = file.Source.Attribution.Environment ?? "";
                row.Host = file.Source.Attribution.Host ?? "";
                row.Site = file.Source.Attribution.Site ?? "";
            }
        });
        Assert.Equal((18, 4), (explorer.RequestCount, explorer.IssueCount));
        var order = samples.SelectMany(f => f.Requests.Select(r => (f.Source.Order, r.Summary)))
            .OrderBy(r => r.Summary.TimeUtc ?? DateTimeOffset.MaxValue).ThenBy(r => r.Order).ThenBy(r => r.Summary.Key.LineNumber)
            .Select(r => (r.Summary.UriStem!, $"{r.Summary.Key.LineNumber}"));
        Assert.Equal(order, explorer.Requests.Select(r => (r.Path, r.Line)));

        var production = explorer.Selection.Root.Children.Single(n => n.Name == "Production");
        explorer.Selection.Root.ToggleCommand.Execute();
        production.Children.Single(n => n.Name == "WEB01").ToggleCommand.Execute();
        production.Children.Single(n => n.Name == "WEB03").ToggleCommand.Execute();
        await Loaded(explorer);
        Assert.Equal((12, 2, 12), (explorer.RequestCount, explorer.IssueCount, explorer.Requests.Count));
        var same = explorer.Requests.Where(r => r.Time == "2026-08-01 14:32:10").ToList();
        Assert.Equal([("WEB01", "6", "200"), ("WEB03", "7", "500")], same.Select(r => (r.Host, r.Line, r.Status)));

        explorer.Selection.ClearFilterCommand.Execute();
        explorer.Tab = ExplorerTab.Issues;
        await Loaded(explorer);
        Assert.Equal(["8", "7", "6", "1"], explorer.Issues.Select(i => i.Line));
    });

    /// <summary>依合成資料的預期結果還原成 W3C 文字，行號一致。</summary>
    private static string Text(SampleFile file)
    {
        var requests = file.Requests.ToDictionary(r => r.Summary.Key.LineNumber, r => r.Summary);
        var issues = file.Issues.ToDictionary(i => i.Key.LineNumber, i => i.Kind);
        var timed = file.Requests[0].Summary.TimeUtc is not null;
        var fields = requests.Keys.Min() - 1;
        return string.Join('\n', Enumerable.Range(1, (int)requests.Keys.Union(issues.Keys).Max()).Select(line =>
            line == fields ? $"#Fields: {(timed ? "date time " : "")}cs-method cs-uri-stem sc-status time-taken"
            : requests.TryGetValue(line, out var r)
                ? $"{(timed ? $"{r.TimeUtc:yyyy-MM-dd HH:mm:ss} " : "")}{r.Method} {r.UriStem} {r.Status} {r.TimeTakenMilliseconds?.ToString() ?? "-"}"
            : !issues.TryGetValue(line, out var kind) ? "#Software: synthetic"
            : kind == IssueKind.InvalidNumber ? "2026-08-01 06:32:30 GET /broken 200 bad"
            : "broken"));
    }

    private async Task<ExplorerViewModel> ImportAsync(string[] paths, Action<IReadOnlyList<PreparedSourceViewModel>>? edit = null)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var shell = new ShellViewModel(_picker, Preparer(), Importer(), Store, zone, Hooked, Rules);
        _picker.Next = paths;
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
        edit?.Invoke([.. shell.Preparation!.Rows]);
        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Results);
        await Loaded(shell.Explorer!);
        return shell.Explorer!;
    }

    private static Task Loaded(ExplorerViewModel explorer) => UiThread.Until(() => !explorer.IsLoading);
}
