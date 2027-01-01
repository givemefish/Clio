using System.Windows.Controls;
using Clio.Storage.Tests;
using StoredSamples = Clio.Presentation.Tests.StoredSamples;
namespace Clio.Desktop.Tests;
public partial class MainWindowTests
{
    [Theory]
    [InlineData("into", false)]
    [InlineData("into", true)]
    [InlineData("offset", false)]
    [InlineData("offset", true)]
    [InlineData("offset-focus", false)]
    public Task Diag(string how, bool slow) => UiThread.Run(async () =>
    {
        await using var samples = new StoredSamples(SampleData.Paging());
        using var ui = new TestWindow(1360, 820, samples);
        await ImportStored(ui);
        var list = ui.Find<ListView>("RequestList");
        var scroll = FindScroll(list)!;
        var log = new List<string>();
        scroll.ScrollChanged += (_, e) => log.Add($"o={e.VerticalOffset} d={e.VerticalChange} ext={e.ExtentHeight} vp={e.ViewportHeight} n={list.Items.Count}");
        if (how == "into") list.ScrollIntoView(list.Items[150]); else scroll.ScrollToVerticalOffset(139);
        await TestWindow.Idle();
        log.Add("-- next");
        if (slow) samples.BeforeReply = _ => Task.Delay(200);
        if (how == "offset-focus") { ui.Find<Button>("NextButton").Focus(); await ui.Press(System.Windows.Input.Key.Enter); }
        else ui.Shell.Explorer!.NextPageCommand.Execute();
        await Loaded(ui);
        log.Add($"-- loaded {scroll.VerticalOffset}");
        await Task.Delay(300);
        log.Add($"-- later {scroll.VerticalOffset}");
        scroll.ScrollToTop();
        await TestWindow.Idle();
        log.Add($"-- top again {scroll.VerticalOffset}");
        Assert.Fail($"{how} {slow}\n" + string.Join("\n", log));
    });
}
