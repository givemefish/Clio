using Clio.Application;
using Clio.Application.Tests;

namespace Clio.Presentation.Tests;

/// <summary>003E 的請求頁連動與返回。真實 DuckDB 的對帳在 Clio.Import.Tests。</summary>
public partial class AnalysisViewModelTests
{
    private void ReplyMatches(long total, params long[] lines) => _queries.Matches[^1].Result.SetResult(new(
        [.. lines.Select(l => new RequestSummary(new(Session, SampleT.A, l), null, "GET", "/pay", 503, 1))], _queries.Matches[^1].Query.PageNumber, total));

    private void OpenMatches()
    {
        Open();
        Reply();
        Analysis.OnlyServerErrorsCommand.Execute();
        // 摘要還沒回應，總數由請求頁取得。
        Analysis.ViewMatchesCommand.Execute();
    }

    [Fact]
    public void E1_matches_use_the_applied_conditions_and_return_keeps_everything()
    {
        OpenGroups();
        ReplyGroups(134, [.. Enumerable.Range(0, 50).Select(i => new GroupKey.Host("正式", $"WEB{i}"))]);
        Groups.NextPageCommand.Execute();
        ReplyGroups(134, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Groups.Selected = Groups.Rows[1];
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        Reply();
        ReplyGroups(134, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Groups.NextPageCommand.Execute();
        ReplyGroups(134, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Groups.Selected = Groups.Rows[1];
        Analysis.MetricIndex = 2;
        // 尚未套用的輸入不列入。
        Analysis.UriText = "/draft";

        var counts = (_queries.Trends.Count, _queries.Summaries.Count, _queries.Groups.Count);
        Analysis.ViewMatchesCommand.Execute();
        Assert.Equal((ExplorerTab.Requests, true, "已套用分析條件"), (Explorer.Tab, Explorer.ShowsConditions, Explorer.ListScopeText));
        var query = _queries.Matches.Single().Query;
        Assert.Equal((_queries.Summaries[^1].Criteria, 1, ExplorerViewModel.PageSize), (query.Criteria, query.PageNumber, query.PageSize));
        ReplyMatches(8, 3, 4);
        Assert.Equal((2, "8", "1 / 1"), (Explorer.Requests.Count, Explorer.RequestCountText, Explorer.PageText));

        Explorer.ReturnToAnalysisCommand.Execute();
        Assert.Equal((ExplorerTab.Analysis, false), (Explorer.Tab, Explorer.ShowsConditions));
        Assert.Equal(counts, (_queries.Trends.Count, _queries.Summaries.Count, _queries.Groups.Count));
        Assert.Equal((SecondMinute, 2, "正式 / WEB02", 2, "/draft"), (Period, Groups.PageNumber, Groups.SelectedName, Analysis.MetricIndex, Analysis.UriText));
    }

    [Fact]
    public void E2_paging_and_total_come_from_the_matches()
    {
        OpenMatches();
        ReplyMatches(450, 2, 3);
        Assert.Equal(("1 / 3", "1–200 / 450 筆", "請求 450 筆"), (Explorer.PageText, Explorer.RangeText, Explorer.RequestTabName));
        Explorer.SelectedRequest = Explorer.Requests[0];
        Explorer.OpenDetailCommand.Execute();
        Assert.NotNull(Explorer.Detail);
        Explorer.NextPageCommand.Execute();
        Explorer.NextPageCommand.Execute();
        Assert.Equal((3, null, null, 0), (_queries.Matches[^1].Query.PageNumber, Explorer.Detail, Explorer.SelectedRequest, Explorer.Requests.Count));
        ReplyMatches(450, 9);
        Assert.Equal(("401–450 / 450 筆", false), (Explorer.RangeText, Explorer.NextPageCommand.CanExecute()));

        // 變更來源或條件都回到第一頁，新的總數出現前不顯示舊值。
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Assert.Equal((1, "…", "", ""), (_queries.Matches[^1].Query.PageNumber, Explorer.RequestCountText, Explorer.PageText, Explorer.RangeText));
        Assert.Equal([SampleT.A, SampleT.B], _queries.Matches[^1].Query.Criteria.Baseline.Background.Sources.Ids!.Order());
        ReplyMatches(450, 2);
        Explorer.NextPageCommand.Execute();
        Analysis.UriText = "/pay";
        Analysis.ApplyCommand.Execute();
        Assert.Equal((1, UriFilter.Exactly("/pay")), (_queries.Matches[^1].Query.PageNumber, _queries.Matches[^1].Query.Criteria.Baseline.Background.Uri));
    }

    [Fact]
    public void E2_issues_ignore_conditions_and_clearing_restores_the_plain_list()
    {
        OpenMatches();
        ReplyMatches(0);
        Assert.Equal((true, "沒有符合分析條件的請求。"), (Explorer.IsPageEmpty, Explorer.EmptyText));
        Explorer.Tab = ExplorerTab.Issues;
        Assert.Equal((1, "只依來源，不套用分析條件", false), (Explorer.IssueCount, Explorer.ListScopeText, Explorer.ShowsConditions));

        // 在解析問題頁改來源，請求頁籤的筆數改由摘要補上。
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Assert.Equal(("…", 3), (Explorer.RequestCountText, _queries.Summaries.Count));
        Reply();
        Assert.Equal("8", Explorer.RequestCountText);

        Explorer.Tab = ExplorerTab.Requests;
        var matches = _queries.Matches.Count;
        Analysis.ClearConditionsCommand.Execute();
        Assert.Equal((matches, "7", "", false), (_queries.Matches.Count, Explorer.RequestCountText, Explorer.ListScopeText, Explorer.CanCancelPage));
        // 由分析頁開啟，清除後仍可返回。
        Assert.True(Explorer.ShowsConditions);
        Explorer.ReturnToAnalysisCommand.Execute();
        Explorer.Tab = ExplorerTab.Requests;
        Assert.False(Explorer.ShowsConditions);
    }

    [Fact]
    public void E3_late_pages_never_replace_the_current_conditions()
    {
        OpenMatches();
        Analysis.UriText = "/pay";
        Analysis.ApplyCommand.Execute();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        var (first, second, third) = (_queries.Matches[0], _queries.Matches[1], _queries.Matches[2]);
        Assert.True(first.Token.IsCancellationRequested && second.Token.IsCancellationRequested);
        first.Result.SetResult(new([], 1, 99));
        second.Result.SetException(new InvalidOperationException());
        Assert.Equal((true, "…", false), (Explorer.IsLoading, Explorer.RequestCountText, Explorer.LoadFailed));
        third.Result.SetResult(new([], 1, 5));
        Assert.Equal((false, "5"), (Explorer.IsLoading, Explorer.RequestCountText));

        // 清除條件後，符合請求的晚到回應也不會改變一般清單。
        Explorer.RetryPageCommand.Execute();
        Analysis.OnlyServerErrorsCommand.Execute();
        Analysis.RemoveStatusCommand.Execute();
        var late = _queries.Matches[^1];
        Analysis.ClearConditionsCommand.Execute();
        late.Result.SetResult(new([], 1, 42));
        Assert.Equal("7", Explorer.RequestCountText);
    }

    [Fact]
    public void E3_canceled_or_failed_page_can_be_retried()
    {
        OpenMatches();
        Assert.True(Explorer.CanCancelPage);
        Explorer.CancelPageCommand.Execute();
        Assert.True(_queries.Matches[0].Token.IsCancellationRequested);
        Assert.Equal((false, true, "已取消查詢，這一頁尚未完成。"), (Explorer.IsLoading, Explorer.LoadFailed, Explorer.LoadFailedText));
        ReplyMatches(8, 2);
        Assert.Empty(Explorer.Requests);

        Explorer.RetryPageCommand.Execute();
        _queries.Matches[^1].Result.SetException(new InvalidOperationException("SELECT secret"));
        Assert.Equal("無法載入這一頁。", Explorer.LoadFailedText);
        Explorer.RetryPageCommand.Execute();
        ReplyMatches(8, 2);
        Assert.Equal((false, 1), (Explorer.LoadFailed, Explorer.Requests.Count));
    }

    [Fact]
    public void Empty_selection_offers_no_matches()
    {
        OpenMatches();
        Explorer.Selection.Root.ToggleCommand.Execute();
        Assert.True(Analysis.IsSelectionEmpty);
        Assert.Equal((false, "0", false), (Analysis.ViewMatchesCommand.CanExecute(), Explorer.RequestCountText, Explorer.IsLoading));
    }
}
