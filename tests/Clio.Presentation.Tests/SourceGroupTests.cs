using Clio.Application;
using Clio.Application.Tests;
using Clio.Demo;

namespace Clio.Presentation.Tests;

/// <summary>003A A3：分組與來源樹對同一份歸屬得到相同的節點。</summary>
public class SourceGroupTests
{
    public static TheoryData<string> Cases => new("sample", "mixed");

    [Theory]
    [MemberData(nameof(Cases))]
    public void A3_groups_match_the_source_tree(string name)
    {
        var sources = name == "sample" ? SampleT.Session(new(Guid.NewGuid())).Sources : Mixed;
        var root = Tree(sources);
        var hosts = root.Children.SelectMany(e => e.Children.Select(h => (Environment: e, Host: h))).ToList();

        Assert.Equal(
            hosts.Select(n => Row(n.Host, n.Environment.Name, n.Host.Name)).Order(),
            SourceGroup.Create(sources, GroupDimension.Host).Select(g => g.Key is GroupKey.Host k
                ? Row(g.SourceIds, k.Environment ?? "未指定環境", k.Name ?? "未指定主機") : "").Order());
        Assert.Equal(
            hosts.SelectMany(n => n.Host.Children.Select(s => Row(s, n.Environment.Name, n.Host.Name, s.Name))).Order(),
            SourceGroup.Create(sources, GroupDimension.Site).Select(g => g.Key is GroupKey.Site k
                ? Row(g.SourceIds, k.Environment ?? "未指定環境", k.HostName ?? "未指定主機",
                    k.Name ?? "未指定站台") : "").Order());
    }

    private static SourceNode Tree(IReadOnlyList<SourceSummary> sources)
    {
        var importer = new ManualImporter();
        var shell = new ShellViewModel(
            new FakePicker { Next = [DemoPath.Create(DemoScenario.Samples)] }, Create.InstantDemo(), importer, new ManualQueries(), Create.Taipei);
        shell.OpenFilesCommand.Execute();
        shell.StartImportCommand.Execute();
        importer.Finish(new ImportOutcome.Completed(new(new(Guid.NewGuid()), sources)));
        return shell.Explorer!.Selection.Root;
    }

    private static IReadOnlyList<SourceSummary> Mixed =>
    [
        Source(9, "Prod", "WEB01", "Shop"), Source(2, "PROD", "WEB02", "shop"), Source(5, " prod", "web01 ", "SHOP"),
        Source(4, null, null, null), Source(8, "未指定環境", "未指定主機", "未指定站台"),
        Source(1, "", " ", ""), Source(3, "Prod", null, "Shop"), Source(6, "Test", "WEB01", "Shop"),
        Source(7, "Prod", "WEB01", null), Source(10, "Prod", "WEB01", "Admin"),
    ];

    private static SourceSummary Source(int id, string? environment, string? host, string? site) =>
        new(id, $"{id}.log", new(environment, host, site, HostEvidence.Manual), 1, 0);

    private static string Row(SourceNode node, params string[] names) => Row(node.Ids, names);

    private static string Row(IReadOnlyList<int> ids, params string[] names) => $"{string.Join(" / ", names)}: {string.Join(",", ids)}";
}
