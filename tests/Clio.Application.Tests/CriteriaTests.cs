namespace Clio.Application.Tests;

public class CriteriaTests
{
    private static readonly AnalysisBackground Background = new(new(Guid.NewGuid()), SourceScope.All, UriFilter.Any);

    [Fact]
    public void A1_scope_keeps_empty_all_unknown_and_duplicate_ids_apart()
    {
        Assert.True(SourceScope.All.IsAll);
        Assert.True(SourceScope.Of([]).IsNone);
        Assert.False(SourceScope.Of([]).IsAll);
        Assert.False(SourceScope.None.Contains(1));
        Assert.Equal([1, 3], SourceScope.Of([3, 1, 3]).Ids);
        Assert.Equal(SourceScope.Of([1, 3]), SourceScope.Of([3, 1, 3]));

        var unknown = SourceScope.Of([99]);
        Assert.False(unknown.IsAll);
        Assert.False(unknown.IsNone);
        Assert.DoesNotContain(SampleT.Files, f => unknown.Contains(f.Id));
    }

    [Fact]
    public void A1_narrowing_never_widens_the_scope()
    {
        Assert.Equal(SourceScope.Of([1, 2]), SourceScope.All.Narrow([2, 1, 2]));
        Assert.Equal(SourceScope.Of([2]), SourceScope.Of([2, 3]).Narrow([1, 2]));
        Assert.Equal(SourceScope.None, SourceScope.Of([2, 3]).Narrow([1]));
        Assert.Equal(SourceScope.None, SourceScope.None.Narrow([1]));
        Assert.Equal(SourceScope.None, SourceScope.All.Narrow([]));
    }

    [Fact]
    public void A1_conditions_are_snapshots_of_their_input()
    {
        List<int> ids = [2, 1];
        var criteria = new AnalysisCriteria(new(Background with { Sources = SourceScope.Of(ids) }, null), StatusFilter.Any);
        ids.Clear();
        ids.Add(3);

        Assert.Equal([1, 2], criteria.Baseline.Background.Sources.Ids);

        var sources = SampleT.Session(Background.Session).Sources.ToList();
        var groups = SourceGroup.Create(sources, GroupDimension.Host);
        sources.Clear();
        Assert.Equal(3, groups.Count);
    }

    [Fact]
    public void A1_scope_ids_cannot_be_rewritten()
    {
        int[] input = [1];
        var scope = SourceScope.Of(input);
        input[0] = 2;

        AssertReadOnly(scope.Ids);
        Assert.Equal((true, false), (scope.Contains(1), scope.Contains(2)));
        Assert.Equal(SourceScope.Of([1]), scope);
        Assert.Empty(SourceScope.All.Ids);
        Assert.Empty(SourceScope.None.Ids);
    }

    [Fact]
    public void A1_group_members_are_snapshots_on_every_creation_path()
    {
        List<int> ids = [1];
        var created = new SourceGroup(new GroupKey.Host("P", "H"), 0, ids);
        var copied = created with { Order = 1 };
        ids[0] = 2;
        ids.Add(3);

        Assert.All([created, copied], group =>
        {
            Assert.Equal([1], group.SourceIds);
            AssertReadOnly(group.SourceIds);
            Assert.Equal(SourceScope.Of([1]), SourceScope.All.Narrow(group.SourceIds));
        });
        // 沒有 init 存取子，with 無法換成外部清單。
        Assert.Null(typeof(SourceGroup).GetProperty(nameof(SourceGroup.SourceIds))!.SetMethod);
        AssertReadOnly(SourceGroup.Create(SampleT.Session(Background.Session).Sources, GroupDimension.Host)[0].SourceIds);
    }

    [Fact]
    public void A1_trend_buckets_are_snapshots()
    {
        List<TrendBucket> buckets = [new(new(0, 1), new(0, new(0, 0)), MatchMetrics.None)];
        var trend = new Trend(null, buckets, 0);
        buckets.Clear();

        AssertReadOnly(trend.Buckets);
        Assert.Single(trend.Buckets);
    }

    private static void AssertReadOnly<T>(IReadOnlyList<T> items)
    {
        Assert.IsNotType<T[]>(items);
        Assert.Throws<NotSupportedException>(() => ((IList<T>)items)[0] = items[0]);
    }

    [Fact]
    public void A1_equal_conditions_compare_equal()
    {
        static AnalysisCriteria Create(SessionId id, string uri) =>
            new(new(new(id, SourceScope.Of([1, 2]), UriFilter.Exactly(uri)), new(10, 20)), StatusFilter.Class(5));

        Assert.Equal(Create(Background.Session, "/pay"), Create(Background.Session, "/pay"));
        Assert.NotEqual(Create(Background.Session, "/pay"), Create(Background.Session, "/Pay"));
        Assert.NotEqual(Create(Background.Session, "/pay"), Create(new(Guid.NewGuid()), "/pay"));
    }

    [Theory]
    [InlineData(20, 10)]
    [InlineData(10, 10)]
    [InlineData(-1, 10)]
    [InlineData(0, UtcTickRange.MaxEnd + 1)]
    [InlineData(UtcTickRange.MaxEnd, UtcTickRange.MaxEnd)]
    public void A1_invalid_periods_are_rejected(long start, long end) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new UtcTickRange(start, end));

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(1000)]
    [InlineData(-500)]
    public void A1_invalid_status_codes_are_rejected(int status) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => StatusFilter.Code(status));

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void A1_invalid_status_classes_are_rejected(int leadingDigit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => StatusFilter.Class(leadingDigit));

    [Theory]
    [InlineData(0, 50)]
    [InlineData(-1, 50)]
    [InlineData(1, 0)]
    public void A1_invalid_pages_are_rejected(int number, int size)
    {
        var criteria = new AnalysisCriteria(new(Background, null), StatusFilter.Any);

        Assert.Throws<ArgumentOutOfRangeException>(() => new MatchQuery(criteria, number, size));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GroupQuery(criteria, GroupDimension.Uri, GroupSort.ServerErrors, number, size));
    }

    /// <summary>建立條件時即拒絕，因此空選來源也不會略過檢查。</summary>
    [Fact]
    public void Unknown_grouping_and_sorting_are_rejected()
    {
        var criteria = new AnalysisCriteria(new(Background with { Sources = SourceScope.None }, null), StatusFilter.Any);

        Assert.Throws<ArgumentOutOfRangeException>(() => new GroupQuery(criteria, (GroupDimension)9, GroupSort.Matches, 1, 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GroupQuery(criteria, GroupDimension.Uri, (GroupSort)9, 1, 50));
    }

    [Fact]
    public void Status_filters_separate_missing_classes_and_codes()
    {
        int?[] statuses = [null, 0, 99, 100, 199, 200, 499, 500, 503, 599, 600, 999];

        Assert.Equal(statuses, statuses.Where(StatusFilter.Any.Matches));
        Assert.Equal([null], statuses.Where(StatusFilter.Missing.Matches));
        Assert.Equal([100, 199], statuses.Where(StatusFilter.Class(1).Matches));
        Assert.Equal([500, 503, 599], statuses.Where(StatusFilter.Class(5).Matches));
        Assert.Equal([503], statuses.Where(StatusFilter.Code(503).Matches));
        Assert.Equal([999], statuses.Where(StatusFilter.Code(999).Matches));
    }

    [Fact]
    public void A3_uri_filters_separate_any_missing_and_exact()
    {
        string?[] uris = [null, "", "/pay", "/Pay", "/pay/", "/p%61y", "未記錄"];

        Assert.Equal(uris, uris.Where(UriFilter.Any.Matches));
        Assert.Equal([null], uris.Where(UriFilter.Missing.Matches));
        Assert.Equal(["/pay"], uris.Where(UriFilter.Exactly("/pay").Matches));
        Assert.Equal(["/p%61y"], uris.Where(UriFilter.Exactly("/p%61y").Matches));
        Assert.Equal([""], uris.Where(UriFilter.Exactly("").Matches));
        Assert.Equal(["未記錄"], uris.Where(UriFilter.Exactly("未記錄").Matches));
        Assert.Throws<ArgumentNullException>(() => UriFilter.Exactly(null!));
        Assert.Equal(UriFilter.Missing, new GroupKey.Uri(null).ToFilter());
        Assert.Equal(UriFilter.Exactly("/pay"), new GroupKey.Uri("/pay").ToFilter());
    }
}
