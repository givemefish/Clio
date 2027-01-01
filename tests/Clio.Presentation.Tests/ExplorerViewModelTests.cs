using Clio.Application;
using Clio.Demo;

namespace Clio.Presentation.Tests;

public class ExplorerViewModelTests
{
    private static readonly SessionId Session = new(Guid.NewGuid());

    private readonly ManualQueries _queries = new();

    private static ExplorerViewModel Demo(DemoScenario scenario = DemoScenario.Samples)
    {
        var demo = Create.InstantDemo();
        var picker = new FakePicker { Next = [DemoPath.Create(scenario)] };
        var shell = new ShellViewModel(picker, demo, demo, demo, Create.Taipei);
        shell.OpenFilesCommand.Execute();
        shell.StartImportCommand.Execute();
        return shell.Explorer!;
    }

    private ExplorerViewModel Manual(long requests = 4, long issues = 3)
    {
        var importer = new ManualImporter();
        var shell = new ShellViewModel(
            new FakePicker { Next = [DemoPath.Create(DemoScenario.Samples)] }, Create.InstantDemo(), importer, _queries, Create.Taipei);
        shell.OpenFilesCommand.Execute();
        shell.StartImportCommand.Execute();
        importer.Finish(new ImportOutcome.Completed(new(Session, [Create.Source(1, "A.log", requests, issues), Create.Source(2, "B.log", 1, 2)])));
        return shell.Explorer!;
    }

    private static Page<RequestSummary> PageOf(params RequestSummary[] items) => new(items, 1, items.Length);

    [Fact]
    public void A3_samples_show_expected_rows_for_all_sources()
    {
        var explorer = Demo();

        Assert.Equal((4, 3), (explorer.RequestCount, explorer.IssueCount));
        Assert.Equal("1–4 / 4 筆", explorer.RangeText);
        Assert.Equal(
            ["A.log 3 200 /orders 0", "A.log 5 503 /orders 未記錄", "A.log 7 200 /health 8", "B.log 4 500 /cart 12"],
            explorer.Requests.Select(r => $"{r.Source} {r.Line} {r.Status} {r.Path} {r.Duration}"));
        Assert.Equal("2026-08-01 22:00:00", explorer.Requests[0].Time);
        Assert.Equal("未記錄", explorer.Requests[1].Time);
        Assert.Equal(StatusTone.ServerError, explorer.Requests[1].Tone);

        explorer.Tab = ExplorerTab.Issues;
        Assert.Equal(
            ["A.log 6 欄位數量不符 未指定", "B.log 1 缺少欄位定義 未指定", "B.log 3 數值格式錯誤 time-taken"],
            explorer.Issues.Select(i => $"{i.Source} {i.Line} {i.Problem} {i.Field}"));
    }

    [Fact]
    public void A3_switching_to_b_changes_both_counts()
    {
        var explorer = Demo();

        explorer.SelectOnly(explorer.File("B.log"));

        Assert.Equal((1, 2), (explorer.RequestCount, explorer.IssueCount));
        Assert.Equal("500", Assert.Single(explorer.Requests).Status);
        explorer.Tab = ExplorerTab.Issues;
        Assert.Contains(explorer.Issues, i => i.Problem == "缺少欄位定義");
    }

    [Fact]
    public void Detail_shows_recorded_missing_and_masked_values()
    {
        var explorer = Demo();
        explorer.SelectedRequest = explorer.Requests[1];
        explorer.OpenDetailCommand.Execute();

        var detail = Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);
        Assert.Contains(new FieldLine("耗時", "未記錄"), detail.Facts);
        Assert.Equal(
            [new("sc-status", "503"), new("cs-uri-stem", "/orders"), new("time-taken", "-"), new("x-trace", "••••")],
            detail.Fields);

        // 明細開啟時換列會直接更新。
        explorer.SelectedRequest = explorer.Requests[0];
        detail = Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);
        Assert.Contains(new FieldLine("耗時", "0 ms"), detail.Facts);
        Assert.Contains(new FieldLine("送出", "4,294,967,296 位元組"), detail.Facts);
        Assert.Contains(new FieldLine("時間", "2026-08-01 22:00:00 UTC+08:00"), detail.Facts);
    }

    [Fact]
    public void Selecting_a_row_does_not_open_the_detail_until_asked()
    {
        var explorer = Demo();

        explorer.SelectedRequest = explorer.Requests[2];
        Assert.Null(explorer.Detail);

        explorer.OpenDetailCommand.Execute();
        explorer.CloseDetailCommand.Execute();
        Assert.Null(explorer.Detail);
        Assert.Same(explorer.Requests[2], explorer.SelectedRequest);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("tab")]
    [InlineData("page")]
    public void Changing_the_list_clears_selection_and_detail(string change)
    {
        var explorer = Demo(change == "page" ? DemoScenario.Paging : DemoScenario.Samples);
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        Assert.NotNull(explorer.Detail);

        switch (change)
        {
            case "source":
                explorer.File("B.log").ToggleCommand.Execute();
                break;
            case "tab":
                explorer.Tab = ExplorerTab.Issues;
                break;
            default:
                explorer.NextPageCommand.Execute();
                break;
        }

        Assert.Null(explorer.Detail);
        Assert.Null(explorer.SelectedRequest);
        Assert.Null(explorer.SelectedIssue);
    }

    [Fact]
    public void Paging_covers_401_rows_and_stops_at_both_ends()
    {
        var explorer = Demo(DemoScenario.Paging);

        Assert.Equal(200, explorer.Requests.Count);
        Assert.False(explorer.PreviousPageCommand.CanExecute());
        explorer.NextPageCommand.Execute();
        Assert.Equal("201–400 / 401 筆", explorer.RangeText);
        explorer.NextPageCommand.Execute();

        var last = Assert.Single(explorer.Requests);
        Assert.Equal(("/item/401", "402"), (last.Path, last.Line));
        Assert.Equal("3 / 3", explorer.PageText);
        Assert.False(explorer.NextPageCommand.CanExecute());

        explorer.Tab = ExplorerTab.Issues;
        Assert.Equal((1, "0 筆", "0 / 0"), (explorer.PageNumber, explorer.RangeText, explorer.PageText));
        Assert.True(explorer.IsPageEmpty);
        Assert.False(explorer.NextPageCommand.CanExecute());
        Assert.False(explorer.PreviousPageCommand.CanExecute());
    }

    [Fact]
    public void Late_page_response_never_overwrites_the_current_one()
    {
        var explorer = Manual();
        explorer.File("B.log").ToggleCommand.Execute();
        explorer.Selection.ClearFilterCommand.Execute();
        explorer.File("A.log").ToggleCommand.Execute();
        Assert.Equal(
            [SourceScope.All, SourceScope.Of([1]), SourceScope.All, SourceScope.Of([2])],
            _queries.Requests.Select(r => r.Query.Sources));
        Assert.Equal([true, true, true, false], _queries.Requests.Select(r => r.Token.IsCancellationRequested));

        _queries.Requests[3].Result.SetResult(PageOf(Create.Request(Session, 2, 3, "/current")));
        _queries.Requests[2].Result.SetResult(PageOf(Create.Request(Session, 2, 4, "/late")));
        _queries.Requests[1].Result.SetException(new InvalidOperationException());

        Assert.Equal("/current", Assert.Single(explorer.Requests).Path);
        Assert.False(explorer.LoadFailed);
        Assert.False(explorer.IsLoading);
    }

    [Fact]
    public void Failed_page_can_be_retried_in_place()
    {
        var explorer = Manual(requests: 401);
        _queries.Requests[0].Result.SetResult(PageOf());
        explorer.File("B.log").ToggleCommand.Execute();
        explorer.NextPageCommand.Execute();
        Assert.True(explorer.IsLoading);
        _queries.Requests[^1].Result.SetException(new IOException());
        Assert.True(explorer.LoadFailed);

        explorer.RetryPageCommand.Execute();

        Assert.Equal(new PageQuery(Session, SourceScope.Of([1]), 2, ExplorerViewModel.PageSize), _queries.Requests[^1].Query);
        _queries.Requests[^1].Result.SetResult(PageOf(Create.Request(Session, 1, 202)));
        Assert.False(explorer.LoadFailed);
        Assert.Single(explorer.Requests);
    }

    [Fact]
    public void Late_detail_response_never_overwrites_the_selected_one()
    {
        var explorer = Manual();
        var first = Create.Request(Session, 1, 3, "/first");
        var second = Create.Request(Session, 1, 5, "/second");
        _queries.Requests[0].Result.SetResult(PageOf(first, second));
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        explorer.SelectedRequest = explorer.Requests[1];

        _queries.Details[1].Result.SetResult(Create.Detail(second));
        _queries.Details[0].Result.SetResult(Create.Detail(first));

        Assert.Equal("/second", ((RequestDetailContent)explorer.Detail!.Content!).Row.Path);
    }

    [Fact]
    public void Detail_reports_missing_rows_and_can_retry_failures()
    {
        var explorer = Manual();
        var row = Create.Request(Session, 1, 3);
        _queries.Requests[0].Result.SetResult(PageOf(row));
        explorer.SelectedRequest = explorer.Requests[0];
        explorer.OpenDetailCommand.Execute();
        _queries.Details[0].Result.SetException(new IOException("SECRET-TOKEN"));
        Assert.Equal("無法載入明細。", explorer.Detail!.Message);
        Assert.True(explorer.Detail.CanRetry);

        explorer.RetryDetailCommand.Execute();
        _queries.Details[1].Result.SetResult(null);

        Assert.Equal("找不到這筆資料。", explorer.Detail!.Message);
        Assert.False(explorer.Detail.CanRetry);
        Assert.Null(explorer.Detail.Content);
    }

    [Fact]
    public void Issue_detail_needs_no_query_and_describes_the_location()
    {
        var explorer = Manual();
        explorer.Tab = ExplorerTab.Issues;
        _queries.Issues[0].Result.SetResult(new([new(new(Session, 2, 3), IssueKind.InvalidNumber, "time-taken")], 1, 1));
        explorer.SelectedIssue = explorer.Issues[0];
        explorer.OpenDetailCommand.Execute();

        var issue = Assert.IsType<IssueRowViewModel>(explorer.Detail!.Content);
        Assert.Equal(("B.log", "3", "time-taken"), (issue.Source, issue.Line, issue.Field));
        Assert.Empty(_queries.Details);
    }
}
