using Clio.Application;
using Clio.Application.Tests;

namespace Clio.Presentation.Tests;

/// <summary>003D 的分組、套用與回上一步。統計值由測試提供，真實 DuckDB 的對帳在 Clio.Import.Tests。</summary>
public partial class AnalysisViewModelTests
{
    private GroupListViewModel Groups => Analysis.Groups;

    private static GroupRow Row(GroupKey key, long matches = 1) => new(key, new(2, new(1, 2)), matches);

    private void OpenGroups()
    {
        _queries.HoldGroups = true;
        Open();
        Reply();
    }

    private void ReplyGroups(long total, params GroupKey[] keys) => _queries.Groups[^1].Result.SetResult(new([.. keys.Select(k => Row(k))], _queries.Groups[^1].Query.PageNumber, total));

    private static GroupKey[] Uris(int page) => [.. Enumerable.Range((page - 1) * 50, 50).Select(i => new GroupKey.Uri($"/{i:000}"))];

    [Fact]
    public void D3_sort_and_dimension_return_to_the_first_page()
    {
        OpenGroups();
        Assert.Equal((GroupDimension.Host, GroupSort.ServerErrors, 1, 50), Query());
        Groups.IsByUri = true;
        Assert.Equal((GroupDimension.Uri, GroupSort.ServerErrors, 1, 50), Query());
        ReplyGroups(134, Uris(1));
        Assert.Equal(("1 / 3", "1–50 / 134 組", false), (Groups.PageText, Groups.RangeText, Groups.PreviousPageCommand.CanExecute()));

        Groups.NextPageCommand.Execute();
        Groups.NextPageCommand.Execute();
        Assert.Equal(3, Query().Page);
        Assert.Equal(("3 / 3", false, 0), (Groups.PageText, Groups.NextPageCommand.CanExecute(), Groups.Rows.Count));
        ReplyGroups(134, Uris(3)[..34]);
        Assert.Equal("101–134 / 134 組", Groups.RangeText);

        Groups.SortIndex = 1;
        Assert.Equal((GroupDimension.Uri, GroupSort.ErrorRate, 1, 50), Query());
        ReplyGroups(134, Uris(1));
        Groups.NextPageCommand.Execute();
        Groups.IsBySite = true;
        Assert.Equal((GroupDimension.Site, GroupSort.ErrorRate, 1, 50), Query());
        Assert.Equal(("", "", false), (Groups.PageText, Groups.RangeText, Groups.NextPageCommand.CanExecute()));
        Assert.Single(_queries.Trends);
        Assert.Single(_queries.Summaries);
    }

    [Fact]
    public void D3_changed_conditions_return_to_the_first_page()
    {
        OpenGroups();
        foreach (var change in new Action[]
        {
            () => Analysis.OnlyServerErrorsCommand.Execute(),
            () => Explorer.Selection.Root.Children[1].ToggleCommand.Execute(),
            () => { Reply(); Analysis.MoveTo(1, extend: false); Analysis.CommitSelection(); },
            () => { Analysis.UriText = "/pay"; Analysis.ApplyCommand.Execute(); },
        })
        {
            ReplyGroups(134, Uris(1));
            Groups.NextPageCommand.Execute();
            var before = _queries.Groups.Count;
            change();
            Assert.Equal((before + 1, 1), (_queries.Groups.Count, Query().Page));
            Assert.Equal(_queries.Summaries[^1].Criteria, _queries.Groups[^1].Query.Criteria);
        }
    }

    [Fact]
    public void D3_late_pages_and_dimensions_never_mix()
    {
        OpenGroups();
        Groups.IsByUri = true;
        ReplyGroups(134, Uris(1));
        Groups.NextPageCommand.Execute();
        Groups.NextPageCommand.Execute();
        Groups.IsByHost = true;
        var (second, third, host) = (_queries.Groups[^3], _queries.Groups[^2], _queries.Groups[^1]);
        Assert.True(second.Token.IsCancellationRequested && third.Token.IsCancellationRequested);

        second.Result.SetResult(new([Row(new GroupKey.Uri("/late"))], 2, 134));
        Assert.True(Groups.Panel.IsLoading);
        host.Result.SetResult(new([Row(new GroupKey.Host("正式", "WEB01"))], 1, 1));
        third.Result.SetException(new InvalidOperationException());
        _queries.Groups[0].Result.SetResult(new([], 1, 0));
        Assert.Equal("正式 / WEB01", Assert.Single(Groups.Rows).Name);
        Assert.Equal(("1 / 1", PanelState.Ready), (Groups.PageText, Groups.Panel.State));
    }

    [Fact]
    public void Selecting_a_group_changes_nothing_until_it_is_applied()
    {
        OpenGroups();
        ReplyGroups(2, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Assert.False(Analysis.ApplyGroupCommand.CanExecute());
        Groups.Selected = Groups.Rows[1];
        Assert.Equal((true, "正式 / WEB02", 1, 1), (Analysis.ApplyGroupCommand.CanExecute(), Groups.SelectedName, _queries.Summaries.Count, _queries.Groups.Count));
        Assert.True(Explorer.Selection.Scope.IsAll);
        Assert.False(Analysis.BackCommand.CanExecute());
    }

    [Fact]
    public void D2_back_restores_each_step_with_a_single_query()
    {
        OpenGroups();
        Explorer.Selection.Root.Children[1].ToggleCommand.Execute();
        Analysis.StatusIndex = 7;
        Analysis.StatusCodeText = "500";
        Analysis.ApplyCommand.Execute();
        Reply();
        Analysis.MoveTo(1, extend: false);
        Analysis.CommitSelection();
        Groups.IsByUri = true;
        Groups.SortIndex = 2;
        ReplyGroups(134, Uris(1));
        Groups.NextPageCommand.Execute();
        ReplyGroups(134, Uris(2));
        Groups.Selected = Groups.Rows[7];
        var first = _queries.Groups[^1].Query;

        Analysis.ApplyGroupCommand.Execute();
        Assert.Equal((UriFilter.Exactly("/057"), StatusFilter.Code(500)), Last());
        Assert.Equal(("/057", false, 1), (Analysis.UriText, Analysis.HasPendingConditions, Query().Page));
        Assert.Equal("還原到套用「/057」之前", Analysis.BackText);

        Groups.IsByHost = true;
        ReplyGroups(2, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Groups.Selected = Groups.Rows[1];
        var second = _queries.Groups[^1].Query;
        Analysis.ApplyGroupCommand.Execute();
        Assert.Equal([SampleT.B], _queries.Groups[^1].Query.Criteria.Baseline.Background.Sources.Ids!);
        Assert.Equal((3, 1), (Explorer.Selection.RequestCount, Explorer.Selection.Chips.Count));

        // 套用後另外改過的條件也一併還原。
        Analysis.ClearConditionsCommand.Execute();
        Explorer.TimeZone.SelectedIndex = 1;

        var counts = (_queries.Trends.Count, _queries.Summaries.Count, _queries.Groups.Count);
        Analysis.BackCommand.Execute();
        Assert.Equal((counts.Item1 + 1, counts.Item2 + 1, counts.Item3 + 1), (_queries.Trends.Count, _queries.Summaries.Count, _queries.Groups.Count));
        AssertSame(second, _queries.Groups[^1].Query);
        ReplyGroups(2, new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"));
        Assert.Equal("正式 / WEB02", Groups.SelectedName);

        Analysis.BackCommand.Execute();
        AssertSame(first, _queries.Groups[^1].Query);
        Assert.Equal((true, true, "", 7, "500"), (Groups.IsByUri, Explorer.Selection.Root.Children[1].IsChecked == false, Analysis.UriText, Analysis.StatusIndex, Analysis.StatusCodeText));
        ReplyGroups(134, Uris(2));
        Assert.Equal(("/057", "2 / 3", false, ""), (Groups.SelectedName, Groups.PageText, Analysis.BackCommand.CanExecute(), Analysis.BackText));
        Assert.Equal(SecondMinute, Period);
        Assert.Equal(1, Explorer.TimeZone.SelectedIndex);

        static void AssertSame(GroupQuery expected, GroupQuery actual)
        {
            Assert.Equal(expected.Criteria.Baseline.Background.Sources.Ids?.Order(), actual.Criteria.Baseline.Background.Sources.Ids?.Order());
            Assert.Equal(
                (expected.Criteria.Baseline.Background.Uri, expected.Criteria.Baseline.Period, expected.Criteria.Status, expected.Dimension, expected.Sort, expected.PageNumber),
                (actual.Criteria.Baseline.Background.Uri, actual.Criteria.Baseline.Period, actual.Criteria.Status, actual.Dimension, actual.Sort, actual.PageNumber));
        }
    }

    [Fact]
    public void D2_host_group_keeps_only_checked_files()
    {
        OpenGroups();
        ReplyGroups(3, new GroupKey.Host("正式", "web01"), new GroupKey.Host("測試", "WEB01"));
        Groups.Selected = Groups.Rows[1];
        Analysis.ApplyGroupCommand.Execute();
        Assert.Equal([SampleT.C], _queries.Groups[^1].Query.Criteria.Baseline.Background.Sources.Ids!);

        // 範圍已經只剩這一組，再套用不會改變任何條件。
        ReplyGroups(1, new GroupKey.Host("測試", "WEB01"));
        Groups.Selected = Groups.Rows[0];
        Assert.False(Analysis.ApplyGroupCommand.CanExecute());
    }

    [Fact]
    public void D2_missing_url_is_not_the_same_as_any()
    {
        OpenGroups();
        Groups.IsByUri = true;
        ReplyGroups(1, new GroupKey.Uri(null));
        Groups.Selected = Groups.Rows[0];
        Assert.Equal("（未記錄 URL）", Groups.SelectedName);
        Analysis.ApplyGroupCommand.Execute();
        Assert.Equal(UriFilter.Missing, Last().Item1);
        Assert.Equal(("", "未記錄", "URL：未記錄", false), (Analysis.UriText, Analysis.UriHint, Analysis.UriTag, Analysis.HasPendingConditions));

        // 只改狀態時保留未記錄。
        Analysis.StatusIndex = 5;
        Analysis.ApplyCommand.Execute();
        Assert.Equal((UriFilter.Missing, StatusFilter.Class(5)), Last());
        Analysis.RemoveUriCommand.Execute();
        Assert.Equal((UriFilter.Any, "不限"), (Last().Item1, Analysis.UriHint));
    }

    [Fact]
    public void D2_new_session_has_no_previous_steps()
    {
        OpenGroups();
        ReplyGroups(1, new GroupKey.Host("正式", "WEB01"));
        Groups.Selected = Groups.Rows[0];
        Analysis.ApplyGroupCommand.Execute();
        StartImport();
        _importer.Finish(new ImportOutcome.Canceled());
        Assert.True(Analysis.BackCommand.CanExecute());

        Import(new SessionId(Guid.NewGuid()));
        Explorer.Tab = ExplorerTab.Analysis;
        Assert.False(Analysis.BackCommand.CanExecute());
        Assert.True(Explorer.Selection.Scope.IsAll);
    }

    [Fact]
    public void Failed_or_canceled_groups_are_retried_alone()
    {
        OpenGroups();
        _queries.Groups[^1].Result.SetException(new InvalidOperationException("SELECT secret"));
        Assert.Equal(("無法取得分組，請重試。", true), (Groups.Panel.Message, Analysis.CanRetry));
        Analysis.RetryCommand.Execute();
        Analysis.CancelQueryCommand.Execute();
        Assert.Equal(PanelState.Canceled, Groups.Panel.State);
        Analysis.RetryCommand.Execute();
        ReplyGroups(0);
        Assert.Equal((true, "0 / 0", "0 組", 1, 1), (Groups.IsEmpty, Groups.PageText, Groups.RangeText, _queries.Trends.Count, _queries.Summaries.Count));

        Explorer.Selection.Root.ToggleCommand.Execute();
        var count = _queries.Groups.Count;
        Groups.IsByUri = true;
        Groups.SortIndex = 1;
        Assert.Equal((count, PanelState.Idle), (_queries.Groups.Count, Groups.Panel.State));
    }

    private (GroupDimension Dimension, GroupSort Sort, int Page, int Size) Query()
    {
        var query = _queries.Groups[^1].Query;
        return (query.Dimension, query.Sort, query.PageNumber, query.PageSize);
    }
}
