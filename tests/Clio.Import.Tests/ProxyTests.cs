using Clio.Application;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>004B：可信代理的逐跳判讀，由合成檔匯入後依來源與行號回查。</summary>
public sealed class ProxyTests : ImportFixture
{
    private const string Field = "X-Forwarded-For";

    private string ProxyPath => Path.Combine(Root, "settings", "proxy.json");

    private static ProxySettings Settings(params string[] networks) => ProxySettings.TryCreate(networks, [Field]).Settings!;

    /// <summary>匯入一筆並傳回判讀結果，空白依 IIS 的寫法記為 +。</summary>
    private async Task<ClientOrigin> OriginAsync(ProxySettings settings, string peer, string forwarded)
    {
        var path = Write("one.log", Log($"c-ip {Field}", $"{peer} {forwarded.Replace(' ', '+')}"));
        var session = (await ImportAsync(Request(await PrepareAsync(path)) with { ProxySettings = settings })).Session;
        return await OriginAsync(session, 2);
    }

    private async Task<ClientOrigin> OriginAsync(SessionSummary session, long line)
    {
        var detail = await Store.GetRequestDetailAsync(new(session.Id, session.Sources[0].SourceId, line), default);
        // 只保留缺值記號，其餘一律遮罩。
        Assert.True(detail!.Fields.Single(f => f.Name == Field).Value is null or "-");
        return detail.Context.Origin;
    }

    [Theory]
    [InlineData("198.51.100.9")]
    [InlineData("10.0.0.1")]
    [InlineData("not-an-address")]
    [InlineData(",,")]
    [InlineData("-")]
    public async Task B1_an_untrusted_peer_ignores_any_forwarded_value(string forged)
    {
        var origin = await OriginAsync(Settings("10.0.0.0/8"), "192.0.2.10", forged);
        Assert.Equal(("192.0.2.10", "192.0.2.10", OriginEvidence.DirectPeer, null), (origin.Peer, origin.Source, origin.Evidence, origin.UnknownReason));
    }

    [Theory]
    [InlineData("10.0.0.2", "192.0.2.10, 10.0.0.1", "192.0.2.10")] // 任務書 B1
    [InlineData("10.0.0.2", "198.51.100.9, 192.0.2.10", "192.0.2.10")] // 任務書 B2：左側可能由用戶端偽造
    [InlineData("10.0.0.2", "192.0.2.10", "192.0.2.10")]
    [InlineData("10.0.0.2", "10.9.9.9, 192.0.2.10, 10.0.0.1, 10.0.0.3", "192.0.2.10")] // 不可信位址左側的可信位址也不採用
    [InlineData("10.0.0.2", "9.255.255.255, 10.0.0.0, 10.255.255.255", "9.255.255.255")] // 網段首尾可信
    [InlineData("10.0.0.2", "192.0.2.10, 11.0.0.0", "11.0.0.0")] // 網段之外的下一個位址
    [InlineData("::ffff:10.0.0.2", "::ffff:192.0.2.10, ::ffff:10.0.0.1", "192.0.2.10")]
    [InlineData("2001:db8:1::2", "2001:DB8:2:0::9, 2001:db8:1:ffff::1, 10.0.0.1", "2001:db8:2::9")]
    [InlineData("2001:db8:1::2", "192.0.2.10, 2001:db8:0:ffff::1", "2001:db8:0:ffff::1")]
    public async Task B1_B2_the_first_untrusted_hop_from_the_right_is_the_source(string peer, string forwarded, string source)
    {
        var origin = await OriginAsync(Settings("10.0.0.0/8", "2001:db8:1::/48"), peer, forwarded);
        Assert.Equal((source, OriginEvidence.ForwardedChain, null), (origin.Source, origin.Evidence, origin.UnknownReason));
        Assert.Equal(peer.Replace("::ffff:", ""), origin.Peer);
    }

    [Theory]
    [InlineData("-", OriginUnknownReason.ForwardedValueMissing)]
    [InlineData("10.0.0.1", OriginUnknownReason.AllHopsTrusted)]
    [InlineData("10.0.0.3, ::ffff:10.0.0.1", OriginUnknownReason.AllHopsTrusted)]
    [InlineData("192.0.2.10,", OriginUnknownReason.EmptyHop)]
    [InlineData("192.0.2.10, , 10.0.0.1", OriginUnknownReason.EmptyHop)]
    [InlineData("unknown, 192.0.2.10", OriginUnknownReason.InvalidHop)] // 無效節點在已可判讀的位址左側，整條仍不採用
    [InlineData("192.0.2.10:443, 10.0.0.1", OriginUnknownReason.InvalidHop)]
    [InlineData("localhost", OriginUnknownReason.InvalidHop)] // 可以解析的名稱也不查詢
    public async Task B2_an_unusable_chain_is_unknown_with_its_reason(string forwarded, OriginUnknownReason reason)
    {
        var origin = await OriginAsync(Settings("10.0.0.0/8"), "10.0.0.2", forwarded);
        Assert.Equal(("10.0.0.2", null, OriginEvidence.Unknown, reason), (origin.Peer, origin.Source, origin.Evidence, origin.UnknownReason));
    }

    [Theory]
    [InlineData(ProxySettings.MaxHops, null)]
    [InlineData(ProxySettings.MaxHops + 1, OriginUnknownReason.TooManyHops)]
    public async Task B2_the_hop_limit_applies_to_imported_rows(int hops, OriginUnknownReason? reason)
    {
        var chain = string.Join(", ", ["192.0.2.10", .. Enumerable.Repeat("10.0.0.1", hops - 1)]);
        var origin = await OriginAsync(Settings("10.0.0.0/8"), "10.0.0.2", chain);
        Assert.Equal((reason is null ? "192.0.2.10" : null, reason), (origin.Source, origin.UnknownReason));
    }

    [Fact]
    public async Task B2_a_value_over_the_length_limit_is_unknown()
    {
        var origin = await OriginAsync(Settings("10.0.0.0/8"), "10.0.0.2", "192.0.2.10".PadRight(ProxySettings.MaxForwardedLength + 1, '+'));
        Assert.Equal(OriginUnknownReason.ForwardedValueTooLong, origin.UnknownReason);
    }

    /// <summary>名稱解析、通訊端與 HTTP 都在獨立的組件，沒有參考就無法使用。</summary>
    [Fact]
    public void B3_reading_and_deriving_cannot_reach_the_network()
    {
        foreach (var assembly in new[] { typeof(IpText), typeof(ImportService), typeof(W3c.W3cLogParser) }.Select(t => t.Assembly))
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                a => a.Name is "System.Net.NameResolution" or "System.Net.Sockets" or "System.Net.Http" or "System.Net.Requests" or "System.Net.Ping");
        }
    }

    [Fact]
    public async Task B3_saved_settings_round_trip_and_hold_only_rules()
    {
        var store = new JsonProxySettingsStore(ProxyPath);
        Assert.Equal(ProxySettings.Empty, await store.LoadAsync(default));
        Assert.False(File.Exists(ProxyPath));
        var settings = Settings("10.0.0.0/8", "2001:db8::/32");
        await store.SaveAsync(settings, default);
        Assert.Equal(settings, await new JsonProxySettingsStore(ProxyPath).LoadAsync(default));
        Assert.Equal(["proxy.json"], Directory.GetFiles(Path.GetDirectoryName(ProxyPath)!).Select(Path.GetFileName));
        await store.SaveAsync(ProxySettings.Empty, default);
        Assert.Equal(ProxySettings.Empty, await store.LoadAsync(default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{ "TrustedNetworks": ["10.0.0.0/8", "10.0.0.1/8"], "ForwardedFields": ["X-Forwarded-For"] }""")]
    [InlineData("""{ "TrustedNetworks": ["10.0.0.0/8"], "ForwardedFields": [null] }""")]
    public async Task B3_a_damaged_settings_file_is_refused_as_a_whole(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProxyPath)!);
        await File.WriteAllTextAsync(ProxyPath, content);
        await Assert.ThrowsAnyAsync<Exception>(() => new JsonProxySettingsStore(ProxyPath).LoadAsync(default));
        Assert.Equal(content, await File.ReadAllTextAsync(ProxyPath));
    }

    /// <summary>由主視窗流程匯入：設定變更只影響之後的匯入，損壞時提示並以直接連線判讀。</summary>
    [Fact]
    public Task B3_changed_settings_apply_only_after_importing_again() => UiThread.Run(async () =>
    {
        var path = Write("a.log", Log($"c-ip {Field}", "10.0.0.2 198.51.100.9,192.0.2.10"));
        var proxies = new JsonProxySettingsStore(ProxyPath);
        await proxies.SaveAsync(Settings("10.0.0.0/8"), default);

        // 不交出工作階段的釋放，才能在重新匯入後回查舊結果。
        var picker = new FakePicker { Next = [path] };
        var shell = new ShellViewModel(picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, rules: Rules, proxies: proxies);
        var first = await ImportAsync();
        Assert.Equal("192.0.2.10", first.Source);
        Assert.Null(shell.Notice);
        var firstKey = shell.Explorer!.Requests[0].Key;

        await proxies.SaveAsync(Settings("10.0.0.0/8", "192.0.2.0/24"), default);
        Assert.Equal(first, (await Store.GetRequestDetailAsync(firstKey, default))!.Context.Origin);
        Assert.Equal("198.51.100.9", (await ImportAsync()).Source);
        Assert.Equal(first, (await Store.GetRequestDetailAsync(firstKey, default))!.Context.Origin);

        await File.WriteAllTextAsync(ProxyPath, "broken");
        Assert.Equal(OriginEvidence.DirectPeer, (await ImportAsync()).Evidence);
        Assert.Equal(NoticeKind.Warning, shell.Notice!.Kind);
        Assert.Contains("無法讀取可信代理設定", shell.Notice.Message);

        async Task<ClientOrigin> ImportAsync()
        {
            shell.OpenFilesCommand.Execute();
            await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
            shell.StartImportCommand.Execute();
            await UiThread.Until(() => shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
            return (await Store.GetRequestDetailAsync(shell.Explorer!.Requests[0].Key, default))!.Context.Origin;
        }
    });
}
