using Clio.Application;

namespace Clio.Import.Tests;

/// <summary>004C：裝置推估與來源站點。User-Agent 依常見格式合成。</summary>
public sealed class DeviceTests : ImportFixture
{
    private const string Secret = SampleLogs.Secret;
    private const string WebKit = "AppleWebKit/537.36 (KHTML, like Gecko)";
    private const string Win = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
    private const string Mac = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)";
    private const string IPhone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko)";
    private const string IPad = "Mozilla/5.0 (iPad; CPU OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko)";

    private static readonly RuleDeviceDetector Detector = new();

    private static (string?, string?, DeviceKind?) Detect(string userAgent)
    {
        var device = Detector.Detect(userAgent);
        // 記錄中的空白為 +，結果須相同。
        Assert.Equal(device, Detector.Detect(userAgent.Replace(' ', '+')));
        Assert.Equal(device, Detector.Detect(userAgent.ToUpperInvariant()));
        Assert.Equal(device, Detector.Detect(userAgent.ToLowerInvariant()));
        return (device.Browser, device.OperatingSystem, device.Kind);
    }

    [Theory]
    [InlineData($"{Win} {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "Windows")]
    [InlineData($"{Win} {WebKit} Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0", "Edge", "Windows")]
    [InlineData($"{Win} {WebKit} Chrome/64.0 Safari/537.36 Edge/17.17134", "Edge", "Windows")]
    [InlineData($"{Win} {WebKit} Chrome/143.0.0.0 Safari/537.36 OPR/120.0.0.0", "Opera", "Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0", "Firefox", "Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 6.1; WOW64; Trident/7.0; rv:11.0) like Gecko", "Internet Explorer", "Windows")]
    [InlineData("Mozilla/4.0 (compatible; MSIE 8.0; Windows NT 6.1)", "Internet Explorer", "Windows")]
    [InlineData($"{Mac} AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", "Safari", "macOS")]
    [InlineData($"{Mac} {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "macOS")]
    [InlineData($"Mozilla/5.0 (X11; Linux x86_64) {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "Linux")]
    [InlineData($"Mozilla/5.0 (X11; CrOS x86_64 14541.0.0) {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "ChromeOS")]
    public void C1_desktop(string userAgent, string browser, string system) =>
        Assert.Equal((browser, system, DeviceKind.Desktop), Detect(userAgent));

    [Theory]
    [InlineData($"Mozilla/5.0 (Linux; Android 10; K) {WebKit} Chrome/143.0.0.0 Mobile Safari/537.36", "Chrome", "Android", DeviceKind.Phone)]
    [InlineData($"Mozilla/5.0 (Linux; Android 10; K) {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "Android", DeviceKind.Tablet)]
    [InlineData($"Mozilla/5.0 (Linux; Android 10; K) {WebKit} SamsungBrowser/28.0 Chrome/130.0.0.0 Mobile Safari/537.36", "Samsung Internet", "Android", DeviceKind.Phone)]
    [InlineData("Mozilla/5.0 (Android 15; Mobile; rv:140.0) Gecko/140.0 Firefox/140.0", "Firefox", "Android", DeviceKind.Phone)]
    [InlineData("Mozilla/5.0 (Android 15; Tablet; rv:140.0) Gecko/140.0 Firefox/140.0", "Firefox", "Android", DeviceKind.Tablet)]
    [InlineData($"Mozilla/5.0 (Linux; Android 12; CUBOT NOTE 30) {WebKit} Chrome/143.0.0.0 Mobile Safari/537.36", "Chrome", "Android", DeviceKind.Phone)]
    [InlineData("Mozilla/5.0 (Linux; U; Android 4.0; xx) AppleWebKit/534.30 (KHTML, like Gecko) Version/4.0 Mobile Safari/534.30", null, "Android", DeviceKind.Phone)]
    [InlineData($"{IPhone} Version/18.0 Mobile/15E148 Safari/604.1", "Safari", "iOS", DeviceKind.Phone)]
    [InlineData($"{IPhone} CriOS/143.0.0.0 Mobile/15E148 Safari/604.1", "Chrome", "iOS", DeviceKind.Phone)]
    [InlineData($"{IPhone} FxiOS/140.0 Mobile/15E148 Safari/604.1", "Firefox", "iOS", DeviceKind.Phone)]
    [InlineData($"{IPhone} Version/18.0 EdgiOS/143.0 Mobile/15E148 Safari/604.1", "Edge", "iOS", DeviceKind.Phone)]
    [InlineData($"{IPhone} Mobile/15E148 Safari Line/15.0.0", "LINE", "iOS", DeviceKind.Phone)]
    [InlineData($"{IPad} Version/18.0 Mobile/15E148 Safari/604.1", "Safari", "iPadOS", DeviceKind.Tablet)]
    [InlineData($"Mozilla/5.0 (Windows Phone 10.0; Android 6.0.1; Microsoft; x) {WebKit} Chrome/52.0 Mobile Safari/537.36 Edge/15.15063", "Edge", "Windows Phone", DeviceKind.Phone)]
    public void C1_phones_and_tablets(string userAgent, string? browser, string system, DeviceKind kind) =>
        Assert.Equal((browser, system, kind), Detect(userAgent));

    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://example.test/bot.html)")]
    [InlineData($"Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X) {WebKit} Chrome/143.0.0.0 Mobile Safari/537.36 (compatible; Googlebot/2.1)")]
    [InlineData("AdsBot-Google (+http://example.test/)")]
    [InlineData("Mozilla/5.0 (compatible; Baiduspider/2.0)")]
    [InlineData("Mozilla/5.0 (compatible; Yahoo! Slurp)")]
    [InlineData($"Mozilla/5.0 (X11; Linux x86_64) {WebKit} HeadlessChrome/143.0.0.0 Safari/537.36")]
    [InlineData("curl/8.9.1")]
    [InlineData("python-requests/2.32.0")]
    [InlineData("Mozilla/5.0 (Windows NT; Windows NT 10.0; zh-TW) WindowsPowerShell/5.1.26100.1")]
    public void C1_bots_keep_no_claimed_browser_or_system(string userAgent) =>
        Assert.Equal((null, null, DeviceKind.Bot), Detect(userAgent));

    [Theory]
    [InlineData($"Mozilla/5.0 (SMART-TV; Linux; Tizen 7.0) {WebKit} Chrome/94.0 TV Safari/537.36", "Chrome", "Tizen")]
    [InlineData($"Mozilla/5.0 (Linux; Android 12; Example TV) {WebKit} Chrome/143.0.0.0 Safari/537.36", "Chrome", "Android")]
    public void C1_other_devices_have_no_kind(string userAgent, string browser, string system) =>
        Assert.Equal((browser, system, null), Detect(userAgent));

    [Theory]
    [InlineData("")]
    [InlineData("+")]
    [InlineData("Mozilla/5.0")]
    [InlineData(Secret)]
    [InlineData("Pipeline/2.0 Botany XChrome/1")] // 只有字中相符
    public void C1_unrecognized_values_are_unknown(string userAgent) => Assert.Equal(DeviceInfo.Unknown, Detector.Detect(userAgent));

    [Fact]
    public void C1_the_length_limit_is_inclusive()
    {
        var longest = "Firefox/1 ".PadRight(RuleDeviceDetector.MaxLength, 'x');
        Assert.Equal("Firefox", Detector.Detect(longest).Browser);
        Assert.Equal(DeviceInfo.Unknown, Detector.Detect(longest + "x"));
    }

    [Theory]
    [InlineData("https://example.test", "https://example.test")]
    [InlineData("HTTPS://Example.TEST/", "https://example.test")]
    [InlineData($"https://example.test/{Secret}?{Secret}#{Secret}", "https://example.test")]
    [InlineData($"https://example.test?{Secret}@other.test/", "https://example.test")]
    [InlineData($"https://example.test#{Secret}", "https://example.test")]
    [InlineData($"http://user:{Secret}@example.test:8080/{Secret}", "http://example.test:8080")]
    [InlineData($"https://{Secret}@{Secret}@example.test/", "https://example.test")]
    [InlineData("https://example.test:443/a", "https://example.test")]
    [InlineData("http://example.test:80/a", "http://example.test")]
    [InlineData("http://example.test:443/a", "http://example.test:443")]
    [InlineData("http://192.0.2.10:8080/a", "http://192.0.2.10:8080")]
    [InlineData("https://[2001:DB8::1]:8443/a", "https://[2001:db8::1]:8443")]
    [InlineData("http://intranet/a", "http://intranet")]
    [InlineData("http://web_01.example.test/a", "http://web_01.example.test")]
    [InlineData("https://xn--fsq.example.test/a", "https://xn--fsq.example.test")]
    public void C2_only_the_site_is_kept(string referer, string site)
    {
        var parsed = RefererParser.Parse(referer);
        Assert.Equal((DerivedState.Known, site), (parsed.State, parsed.Site));
    }

    [Theory]
    [InlineData("")]
    [InlineData(Secret)]
    [InlineData("/relative")]
    [InlineData("//example.test/a")]
    [InlineData("about:blank")]
    [InlineData("ftp://example.test/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("android-app://com.example.test/")]
    [InlineData("https:/example.test/")]
    [InlineData("https://")]
    [InlineData("https:///a")]
    [InlineData("https://:443/")]
    [InlineData("https://user@/")]
    [InlineData("https://example.test:99999/")]
    [InlineData($"https://user:{Secret}/x@example.test/")]
    [InlineData("https://example.test:port/")]
    [InlineData(@"https://example.test\@other.test/")]
    [InlineData("https://exa%6Dple.test/")]
    [InlineData("https://example.test+x/")]
    [InlineData("http://1/")]
    [InlineData("http://0x7f.1/")]
    [InlineData("http://[::1/")]
    [InlineData("https://例子.test/")]
    public void C2_other_forms_are_unknown(string referer) => Assert.Equal(RefererInfo.Unknown, RefererParser.Parse(referer));

    [Fact]
    public void C2_long_values_cost_nothing_extra_but_long_hosts_are_refused()
    {
        Assert.Equal("https://example.test", RefererParser.Parse("https://example.test/" + new string('a', 500_000)).Site);
        Assert.Equal(RefererInfo.Unknown, RefererParser.Parse("https://" + new string('a', 500_000)));
        var host = string.Join('.', Enumerable.Repeat(new string('a', 62), 4))[..250];
        Assert.Equal($"https://{host}", RefererParser.Parse($"https://{host}/").Site);
        Assert.Equal(RefererInfo.Unknown, RefererParser.Parse($"https://{host}.abcd/"));
    }

    /// <summary>以固定種子組合特殊字元，確認不會擲出例外，結果也不含帳密、路徑與查詢。</summary>
    [Fact]
    public void C2_odd_combinations_never_leak_or_throw()
    {
        string[] parts = ["/", "?", "#", "@", ":", "\\", "[", "]", "%40", "%", ".", "..", "-", "_", "1", "::1", "65536", "443", "a.test", "+", "\0", "é"];
        var random = new Random(4);
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 7)).Select(_ => parts[random.Next(parts.Length)]));
            var result = RefererParser.Parse($"https://u:secret@{text}/secret?secret#secret");
            Assert.DoesNotContain("secret", result.Site ?? "");
            Assert.Equal(result.Site is not null, result.State == DerivedState.Known);
        }
    }

    private static string Encode(string value) => value.Replace(' ', '+');

    [Fact]
    public async Task C3_each_segment_reads_its_own_fields_by_source_and_line()
    {
        var chrome = Encode($"{Win} {WebKit} Chrome/143.0.0.0 Safari/537.36");
        var path = Write("a.log", string.Join('\n',
            "#Fields: cs(User-Agent) cs(Referer) sc-status", $"{chrome} https://a.test/{Secret} 200", "- - 200", $"{Secret} {Secret} 200", // 2 至 4
            "#Fields: sc-status CS(REFERER) Cs(User-Agent)", $"200 http://b.test:81/ {chrome}", // 6
            "#Fields: sc-status", "200", // 8
            "#Fields: sc-status cs(Referer)", "200 https://c.test/")); // 10
        var session = await ImportAsync(path);
        Assert.Equal(new RuleDeviceDetector().RulesVersion, session.DeviceRulesVersion);

        var known = DeviceInfo.Known("Chrome", "Windows", DeviceKind.Desktop);
        foreach (var (line, device, referer) in new[]
        {
            (2, known, RefererInfo.Known("https://a.test")), (3, DeviceInfo.Missing, RefererInfo.Missing),
            (4, DeviceInfo.Unknown, RefererInfo.Unknown), (6, known, RefererInfo.Known("http://b.test:81")),
            (8, DeviceInfo.Missing, RefererInfo.Missing), (10, DeviceInfo.Missing, RefererInfo.Known("https://c.test")),
        })
        {
            var detail = await Store.GetRequestDetailAsync(new(session.Id, session.Sources[0].SourceId, line), default);
            Assert.Equal((device, referer), (detail!.Context.Device, detail.Context.Referer));
            Assert.All(detail.Fields.Where(f => f.Name.Contains('(')), f => Assert.True(f.Value is null or "-"));
        }

        Assert.DoesNotContain(Secret, string.Join('\n', Hooked.Rows.Select(r => $"{r} {string.Join('|', r.Fields)}")));
    }

    /// <summary>超過快取容量的相異值仍逐筆判讀正確。</summary>
    [Fact]
    public async Task C3_many_different_values_are_each_detected()
    {
        var path = Write("a.log", Log("cs(User-Agent)", Enumerable.Range(0, 3000).Select(i => i % 2 == 0 ? $"Firefox/{i}" : $"other/{i % 1500}")));
        await ImportAsync(path);
        Assert.Equal(3000, Hooked.Rows.Count);
        Assert.All(Hooked.Rows, r => Assert.Equal(r.Summary.Key.LineNumber % 2 == 0 ? "Firefox" : null, r.Context.Device.Browser));
    }

    private sealed class FixedDetector : IDeviceDetector
    {
        public int RulesVersion => 7;

        public DeviceInfo Detect(string userAgent) => DeviceInfo.Known("自訂", null, null);
    }

    [Fact]
    public async Task C3_the_detector_is_replaceable_and_a_canceled_import_keeps_the_old_result()
    {
        var path = Write("a.log", Log("cs(User-Agent)", "anything", "-"));
        var request = Request(await PrepareAsync(path));
        var importer = new ImportService(Hooked, Rules, devices: new FixedDetector());
        var old = Assert.IsType<ImportOutcome.Completed>(await importer.ImportAsync(request, new NoProgress(), default)).Session;

        using var cancellation = new CancellationTokenSource();
        Hooked.BeforeWrite = _ =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        };
        Assert.IsType<ImportOutcome.Canceled>(await Importer().ImportAsync(request, new NoProgress(), cancellation.Token));
        await AssertOnlyAsync(old, 2, 0);
        Assert.Equal(7, old.DeviceRulesVersion);
        Assert.Equal(["自訂", null], (await DetailsAsync(old)).Select(d => d.Context.Device.Browser));
    }
}
