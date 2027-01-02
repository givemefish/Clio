using System.Text;
using Clio.Application;
using Clio.Storage.Tests;

namespace Clio.Import.Tests;

/// <summary>004A：由合成檔匯入，核對來源資訊、遮罩與匯入生命週期。</summary>
public sealed class ContextTests : ImportFixture
{
    private const string Secret = SampleLogs.Secret;

    private static ProxySettings Settings(string[] networks, params string[] fields) =>
        ProxySettings.TryCreate(networks, fields).Settings!;

    private static ProxySettings Proxy { get; } = Settings(["10.0.0.0/8"], "X-Forwarded-For", "cs(X-Forwarded-For)");

    private async Task<SessionSummary> ImportAsync(ProxySettings settings, params string[] paths) =>
        (await ImportAsync(Request(await PrepareAsync(paths)) with { ProxySettings = settings })).Session;

    private async Task<ClientOrigin> OriginAsync(SessionSummary session, long line) =>
        (await Store.GetRequestDetailAsync(new(session.Id, session.Sources[0].SourceId, line), default))!.Context.Origin;

    private static (string?, string?, OriginEvidence, OriginUnknownReason?) Parts(ClientOrigin o) => (o.Peer, o.Source, o.Evidence, o.UnknownReason);

    private static (string?, string?, OriginEvidence, OriginUnknownReason?) Unknown(OriginUnknownReason reason, string? peer = "10.0.0.2") =>
        (peer, null, OriginEvidence.Unknown, reason);

    private static (string?, string?, OriginEvidence, OriginUnknownReason?) Direct(string peer) => (peer, peer, OriginEvidence.DirectPeer, null);

    private static (string?, string?, OriginEvidence, OriginUnknownReason?) Forwarded(string source, string peer = "10.0.0.2") =>
        (peer, source, OriginEvidence.ForwardedChain, null);

    [Fact]
    public async Task A1_without_settings_every_valid_peer_is_the_source()
    {
        var path = Write("a.log", Log("c-ip X-Forwarded-For sc-status",
            "192.0.2.10 198.51.100.9 200", "10.0.0.2 198.51.100.9 200", "::ffff:192.0.2.10 - 200", "fe80::1%12 - 200",
            "- 198.51.100.9 200", "bad%1 198.51.100.9 200"));
        var session = await ImportAsync(path);
        Assert.Equal(ProxySettings.Empty, session.ProxySettings);
        Assert.Equal(Direct("192.0.2.10"), Parts(await OriginAsync(session, 2)));
        Assert.Equal(Direct("10.0.0.2"), Parts(await OriginAsync(session, 3)));
        Assert.Equal(Direct("192.0.2.10"), Parts(await OriginAsync(session, 4)));
        Assert.Equal(Direct("fe80::1"), Parts(await OriginAsync(session, 5)));
        Assert.Equal(Unknown(OriginUnknownReason.PeerMissing, null), Parts(await OriginAsync(session, 6)));
        Assert.Equal(Unknown(OriginUnknownReason.PeerInvalid, null), Parts(await OriginAsync(session, 7)));

        // 原始 c-ip 獨立保留。
        var details = await DetailsAsync(session);
        Assert.Equal(["192.0.2.10", "10.0.0.2", "::ffff:192.0.2.10", "fe80::1%12", null, "bad%1"], details.Select(d => d.ClientIp));
    }

    [Fact]
    public async Task A1_a_trusted_peer_without_a_configured_field_is_unknown()
    {
        var path = Write("a.log", Log("c-ip X-Forwarded-For", "10.0.0.2 198.51.100.9", "192.0.2.10 198.51.100.9"));
        var session = await ImportAsync(Settings(["10.0.0.0/8"]), path);
        Assert.Equal(Unknown(OriginUnknownReason.ForwardedFieldNotConfigured), Parts(await OriginAsync(session, 2)));
        Assert.Equal(Direct("192.0.2.10"), Parts(await OriginAsync(session, 3)));
    }

    [Fact]
    public async Task A2_each_fields_segment_maps_the_forwarded_field_again()
    {
        var path = Write("a.log", string.Join('\n',
            "#Fields: c-ip x-forwarded-for", "10.0.0.2 198.51.100.9", // 2
            "#Fields: cs(X-Forwarded-For) c-ip", "- 10.0.0.2", "bad 10.0.0.2", // 4、5
            "#Fields: c-ip sc-status", "10.0.0.2 200", // 7
            "#Fields: c-ip X-Forwarded-For cs(X-Forwarded-For)", "10.0.0.2 198.51.100.9 198.51.100.9", "192.0.2.10 a b", // 9、10
            "#Fields: X-Forwarded-For sc-status", "198.51.100.9 200", // 12
            "#Fields: c-ip X-Forwarded-For X-Forwarded-For", "10.0.0.2 198.51.100.9 198.51.100.9")); // 14，同名欄位無法對應
        var session = await ImportAsync(Proxy, path);
        Assert.Equal(Forwarded("198.51.100.9"), Parts(await OriginAsync(session, 2)));
        Assert.Equal(Unknown(OriginUnknownReason.ForwardedValueMissing), Parts(await OriginAsync(session, 4)));
        Assert.Equal(Unknown(OriginUnknownReason.InvalidHop), Parts(await OriginAsync(session, 5)));
        Assert.Equal(Unknown(OriginUnknownReason.ForwardedFieldMissing), Parts(await OriginAsync(session, 7)));
        Assert.Equal(Unknown(OriginUnknownReason.ForwardedFieldDuplicated), Parts(await OriginAsync(session, 9)));
        Assert.Equal(Direct("192.0.2.10"), Parts(await OriginAsync(session, 10)));
        Assert.Equal(Unknown(OriginUnknownReason.PeerMissing, null), Parts(await OriginAsync(session, 12)));

        var issues = await Store.GetIssuesAsync(new(session.Id, SourceScope.All, 1, 10), default);
        Assert.Equal([(13L, IssueKind.InvalidFieldsDirective), (14L, IssueKind.MissingFieldsDirective)],
            issues.Items.Select(i => (i.Key.LineNumber, i.Kind)));
    }

    [Theory]
    [InlineData("198.51.100.9", 1)]
    [InlineData("198.51.100.9,+10.0.0.1", 2)]
    [InlineData("2001:db8::1,::ffff:10.0.0.1", 2)]
    public void A1_valid_chains_keep_their_order(string value, int count)
    {
        var (hops, problem) = ForwardedChain.Parse(value);
        Assert.Null(problem);
        Assert.Equal(count, hops.Count);
        Assert.Equal(count == 2 ? "10.0.0.1" : value, hops[^1].ToString());
    }

    [Theory]
    [InlineData("", OriginUnknownReason.EmptyHop)]
    [InlineData("198.51.100.9,,10.0.0.1", OriginUnknownReason.EmptyHop)]
    [InlineData("198.51.100.9,+", OriginUnknownReason.EmptyHop)]
    [InlineData("unknown,10.0.0.1", OriginUnknownReason.InvalidHop)]
    [InlineData("198.51.100.9:5000", OriginUnknownReason.InvalidHop)]
    [InlineData("example.test", OriginUnknownReason.InvalidHop)]
    public void A1_invalid_chains_are_refused_as_a_whole(string value, OriginUnknownReason reason)
    {
        var (hops, problem) = ForwardedChain.Parse(value);
        Assert.Empty(hops);
        Assert.Equal(reason, problem);
    }

    [Fact]
    public void A1_chain_limits_are_inclusive()
    {
        static string Chain(int count) => string.Join(',', Enumerable.Repeat("10.0.0.1", count));
        Assert.Equal(ProxySettings.MaxHops, ForwardedChain.Parse(Chain(ProxySettings.MaxHops)).Hops.Count);
        Assert.Equal(OriginUnknownReason.TooManyHops, ForwardedChain.Parse(Chain(ProxySettings.MaxHops + 1)).Problem);
        Assert.Null(ForwardedChain.Parse("10.0.0.1".PadRight(ProxySettings.MaxForwardedLength, '+')).Problem);
        Assert.Equal(OriginUnknownReason.ForwardedValueTooLong,
            ForwardedChain.Parse("10.0.0.1".PadRight(ProxySettings.MaxForwardedLength + 1, '+')).Problem);
    }

    /// <summary>各行的轉送值、UA、Referer 與查詢字串都含敏感字串，包含無法判讀與解析失敗的資料列。</summary>
    [Fact]
    public async Task A2_originals_never_reach_the_session_files()
    {
        var path = Write("a.log", Log(
            "date time c-ip X-Forwarded-For cs(User-Agent) cs(Referer) cs-uri-query cs-uri-stem sc-status",
            $"2026-08-01 06:00:00 10.0.0.2 {Secret} Mozilla/{Secret} https://u:{Secret}@example.test/{Secret}?{Secret}#{Secret} q={Secret} /a 200",
            $"2026-08-01 06:00:01 192.0.2.10 198.51.100.77,{Secret} {Secret} {Secret} {Secret} /b 200",
            $"2026-08-01 06:00:02 10.0.0.2 198.51.100.77 {Secret} {Secret} {Secret} /c {Secret}"));
        var session = await ImportAsync(Proxy, path);
        Assert.Equal((2, 1), Counts(session));
        foreach (var detail in await DetailsAsync(session))
        {
            foreach (var name in new[] { "X-Forwarded-For", "cs(User-Agent)", "cs(Referer)", "cs-uri-query" })
            {
                Assert.Null(detail.Fields.Single(f => f.Name == name).Value);
            }

            Assert.DoesNotContain(Secret, $"{detail} {detail.Context}");
            Assert.Equal(DerivedState.Unknown, detail.Context.Device.State);
        }

        Assert.Equal(["https://example.test", null], (await DetailsAsync(session)).Select(d => d.Context.Referer.Site));

        // 交給儲存層的全部內容。
        var written = string.Join('\n', Hooked.Rows.Select(r => $"{r} {string.Join('|', r.Fields)}").Concat(Hooked.Issues.Select(i => $"{i}")));
        Assert.Contains("cs-uri-query", written);
        Assert.DoesNotContain(Secret, written);
        Assert.DoesNotContain("198.51.100.77", written);

        // 暫存檔本身，包含尚未併入主檔的 WAL。DuckDB 在 Windows 會獨占鎖定檔案，只能在其他系統讀取。
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var files = string.Concat(Directory.GetFiles(Sessions, "*", SearchOption.AllDirectories)
            .Select(f => Encoding.Latin1.GetString(File.ReadAllBytes(f))));
        Assert.Contains("cs-uri-query", files);
        Assert.DoesNotContain(Secret, files);
        Assert.DoesNotContain("198.51.100.77", files);
    }

    [Fact]
    public async Task A3_settings_are_fixed_when_the_import_starts()
    {
        var path = Write("a.log", Log("c-ip X-Forwarded-For", Enumerable.Repeat("10.0.0.2 198.51.100.9", 6)));
        var networks = new List<string> { "10.0.0.0/8" };
        var settings = ProxySettings.TryCreate(networks, ["X-Forwarded-For"]).Settings!;
        var request = Request(await PrepareAsync(path)) with { ProxySettings = settings };
        Hooked.BeforeWrite = _ =>
        {
            networks.Clear();
            request = request with { ProxySettings = ProxySettings.Empty };
            return Task.CompletedTask;
        };
        var first = (await ImportAsync(request, new() { BatchRows = 2 })).Session;
        Hooked.BeforeWrite = null;
        Assert.Equal(settings, first.ProxySettings);
        for (var line = 2; line <= 7; line++)
        {
            Assert.Equal(Forwarded("198.51.100.9"), Parts(await OriginAsync(first, line)));
        }

        // 新設定只影響重新匯入的結果，舊工作階段保留原判讀。
        var second = await ImportAsync(ProxySettings.Empty, path);
        Assert.NotEqual(first.ProxySettings, second.ProxySettings);
        Assert.Equal(Direct("10.0.0.2"), Parts(await OriginAsync(second, 2)));
        Assert.Equal(Forwarded("198.51.100.9"), Parts(await OriginAsync(first, 2)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A3_a_canceled_or_failed_import_keeps_the_old_session(bool cancel)
    {
        var path = Write("a.log", Log("c-ip X-Forwarded-For", "10.0.0.2 198.51.100.9", "192.0.2.10 198.51.100.9"));
        var old = await ImportAsync(Proxy, path);
        var request = Request(await PrepareAsync(path)) with { ProxySettings = ProxySettings.Empty };
        using var cancellation = new CancellationTokenSource();
        Hooked.BeforeWrite = _ =>
        {
            if (!cancel)
            {
                throw new StorageException(ImportFailureReason.DiskFull, "測試");
            }

            cancellation.Cancel();
            return Task.CompletedTask;
        };
        var outcome = await Importer().ImportAsync(request, new NoProgress(), cancellation.Token);
        Assert.IsType(cancel ? typeof(ImportOutcome.Canceled) : typeof(ImportOutcome.Failed), outcome);
        await AssertOnlyAsync(old, 2, 0);
        Assert.Equal(Proxy, old.ProxySettings);
        Assert.Equal(Forwarded("198.51.100.9"), Parts(await OriginAsync(old, 2)));
        AssertReleased(path);

        await Store.ReleaseAsync(old.Id);
        Assert.Empty(Directory.GetFileSystemEntries(Sessions));
    }

    [Fact]
    public async Task A3_same_lines_in_two_files_keep_their_own_context()
    {
        var paths = new[] { "192.0.2.10", "192.0.2.11" }.Select((ip, i) => Write($"{i}/u_ex.log", Log("c-ip", ip))).ToArray();
        var session = await ImportAsync(Proxy, paths);
        foreach (var (source, ip) in session.Sources.Zip(["192.0.2.10", "192.0.2.11"]))
        {
            var detail = await Store.GetRequestDetailAsync(new(session.Id, source.SourceId, 2), default);
            Assert.Equal(Direct(ip), Parts(detail!.Context.Origin));
        }
    }
}
