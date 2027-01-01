namespace Clio.Application.Tests;

public class GroupTests
{
    private static SourceSummary Source(int id, string? environment, string? host, string? site) =>
        new(id, $"{id}.log", new(environment, host, site, HostEvidence.Manual), 1, 0);

    [Fact]
    public void A3_sample_hosts_with_the_same_name_stay_in_their_environment()
    {
        var sources = SampleT.Session(new(Guid.NewGuid())).Sources;

        var hosts = SourceGroup.Create(sources, GroupDimension.Host);
        Assert.Equal<GroupKey>(
            [new GroupKey.Host("正式", "WEB01"), new GroupKey.Host("正式", "WEB02"), new GroupKey.Host("測試", "WEB01")],
            hosts.Select(g => g.Key));
        Assert.Equal([[SampleT.A], [SampleT.B], [SampleT.C]], hosts.Select(g => g.SourceIds));
        Assert.Equal(3, SourceGroup.Create(sources, GroupDimension.Site).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => SourceGroup.Create(sources, GroupDimension.Uri));
    }

    [Fact]
    public void A3_names_ignore_case_and_outer_spaces_and_keep_the_first_spelling()
    {
        SourceSummary[] sources =
        [
            Source(7, "Prod", "Web01", "Shop"), Source(3, "PROD", "WEB02", "shop"), Source(5, " prod ", " web01 ", "SHOP"),
        ];

        var hosts = SourceGroup.Create(sources, GroupDimension.Host);
        Assert.Equal([[7, 5], [3]], hosts.Select(g => g.SourceIds));
        Assert.Equal([0, 1], hosts.Select(g => g.Order));
        Assert.Equal(("Prod", "Web01"), Names(hosts[0]));
        // 環境的寫法取自來源樹的同一節點，而不是該主機的第一個檔案。
        Assert.Equal(("Prod", "WEB02"), Names(hosts[1]));
        Assert.Equal([[7, 5], [3]], SourceGroup.Create(sources, GroupDimension.Site).Select(g => g.SourceIds));

        static (string?, string?) Names(SourceGroup group) =>
            group.Key is GroupKey.Host host ? (host.Environment, host.Name) : default;
    }

    [Fact]
    public void A3_missing_names_differ_from_the_same_display_text()
    {
        SourceSummary[] sources =
        [
            Source(1, null, null, null), Source(2, "未指定環境", "未指定主機", "未指定站台"), Source(3, " ", "", null),
            Source(4, null, "未指定主機", null),
        ];

        Assert.Equal([[1, 3], [2], [4]], SourceGroup.Create(sources, GroupDimension.Host).Select(g => g.SourceIds));
        Assert.Equal([[1, 3], [2], [4]], SourceGroup.Create(sources, GroupDimension.Site).Select(g => g.SourceIds));
        Assert.NotEqual(new GroupKey.Uri(null), new GroupKey.Uri("未記錄"));
    }

    [Fact]
    public void A3_keys_compare_by_their_own_rules()
    {
        var host = new GroupKey.Host("PROD", " web01");
        Assert.Equal(new GroupKey.Host("prod", "WEB01"), host);
        Assert.Equal(new GroupKey.Host("prod", "WEB01").GetHashCode(), host.GetHashCode());
        Assert.NotEqual<GroupKey>(host, new GroupKey.Site("PROD", "web01", null));
        Assert.Equal(new GroupKey.Site("prod", "WEB01", "shop"), new GroupKey.Site("PROD", "web01", "SHOP"));
        Assert.NotEqual(new GroupKey.Site("prod", "WEB01", "shop"), new GroupKey.Site("prod", "WEB01", null));
        Assert.NotEqual(new GroupKey.Uri("/pay"), new GroupKey.Uri("/Pay"));
    }

    [Fact]
    public void Site_groups_split_a_host_and_narrow_only_the_current_scope()
    {
        SourceSummary[] sources =
            [Source(1, "P", "H", "S1"), Source(2, "P", "H", "S2"), Source(3, "P", "H", "S1"), Source(4, "P", "H", null)];

        var sites = SourceGroup.Create(sources, GroupDimension.Site);
        Assert.Equal([[1, 3], [2], [4]], sites.Select(g => g.SourceIds));
        Assert.Equal(SourceScope.Of([3]), SourceScope.Of([2, 3]).Narrow(sites[0].SourceIds));
        Assert.Equal([1, 2, 3, 4], Assert.Single(SourceGroup.Create(sources, GroupDimension.Host)).SourceIds);
    }
}
