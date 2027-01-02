using System.Net;
using Clio.Application;

namespace Clio.GeoIp.Tests;

/// <summary>
/// 004D：離線位置查詢。文件範例位址屬於保留網段，依規格不查詢，
/// 因此命中的案例改用公開網段內的任意位址。位置全部是虛構的，測試也不連外。
/// </summary>
public sealed class MmdbLocatorTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"clio 位置's {Guid.NewGuid():N}");
    private readonly MmdbLocator _locator = new();

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _locator.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private static MmdbWriter Sample(string type = "Clio-Test-City") => new MmdbWriter { Type = type }
        .Place("1.2.3.0/24", "AA", "Country A", "Region A")
        .Place("1.2.4.0/24", "BB", "Country B")
        .Place("2400:1234::/32", "CC", "Country C", "Region C")
        .Add("1.2.5.0/24", "empty", new Dictionary<string, object> { ["continent"] = "x" })
        // 保留與私有位址即使在資料庫中也不採用。
        .Place("10.0.0.0/8", "XX", "Wrong").Place("192.0.2.0/24", "XX", "Wrong");

    private string Write(byte[] content, string name = "geo.mmdb")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private async Task<GeoDatabaseInfo> OpenAsync(byte[] content)
    {
        var result = await _locator.OpenAsync(Write(content), default);
        Assert.Null(result.Failure);
        return result.Database!;
    }

    private Task<GeoLocation> LocateAsync(string address) => _locator.LocateAsync(ClientOrigin.Direct(IPAddress.Parse(address)), default);

    private static GeoLocation A => GeoLocation.Found("AA", "Country A", "Region A");

    private static GeoLocation Without(GeoState state) => GeoLocation.Without(state);

    /// <summary>檔案沒有遺留的控制代碼。Windows 會拒絕獨占開啟中的檔案。</summary>
    private static void AssertReleased(string path)
    {
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        if (OperatingSystem.IsLinux())
        {
            Assert.DoesNotContain(path, File.ReadAllText("/proc/self/maps"));
            Assert.DoesNotContain(path, Directory.GetFiles("/proc/self/fd").Select(f => new FileInfo(f).LinkTarget));
        }
    }

    [Fact]
    public async Task D1_it_is_disabled_until_a_file_is_chosen_and_after_closing()
    {
        Assert.Null(_locator.Current);
        Assert.Equal(Without(GeoState.Disabled), await LocateAsync("1.2.3.4"));
        Assert.Equal(Without(GeoState.Disabled), await LocateAsync("10.0.0.1"));
        var info = await OpenAsync(Sample().ToArray());
        Assert.Equal(info, _locator.Current);
        Assert.Equal(A, await LocateAsync("1.2.3.4"));
        await _locator.CloseAsync();
        Assert.Null(_locator.Current);
        Assert.Equal(Without(GeoState.Disabled), await LocateAsync("1.2.3.4"));
    }

    [Theory]
    [InlineData("GeoLite2-City", "MaxMind", "GeoLite Data created by MaxMind")]
    [InlineData("GeoIP2-Country", "MaxMind", "MaxMind GeoIP")]
    [InlineData("DBIP-City-Lite", "DB-IP", "db-ip.com")]
    [InlineData("Clio-Test-City", null, null)]
    public async Task D1_the_version_source_and_license_are_reported(string type, string? provider, string? attribution)
    {
        var info = await OpenAsync(Sample(type).ToArray());
        Assert.Equal((type, MmdbWriter.BuiltAt, 6, "合成資料"), (info.Type, info.BuiltAt, info.IpVersion, info.Description));
        Assert.Equal(provider, info.License?.Provider);
        if (attribution is not null)
        {
            Assert.Contains(attribution, info.License!.Attribution);
        }
    }

    [Fact]
    public async Task D1_other_databases_and_versions_are_refused()
    {
        var asn = new MmdbWriter { Type = "GeoLite2-ASN" }.Place("1.2.3.0/24", "AA", "A").ToArray();
        Assert.Equal(GeoOpenFailure.UnsupportedType, (await _locator.OpenAsync(Write(asn), default)).Failure);
        var version = new MmdbWriter { MajorVersion = 3 }.Place("1.2.3.0/24", "AA", "A").ToArray();
        Assert.Equal(GeoOpenFailure.InvalidFormat, (await _locator.OpenAsync(Write(version), default)).Failure);
        Assert.Null(_locator.Current);
    }

    /// <summary>沒有參考名稱解析、通訊端或 HTTP 組件，因此無法下載資料庫或傳送 IP。讀取套件也一併檢查。</summary>
    [Fact]
    public void D1_nothing_can_reach_the_network()
    {
        foreach (var assembly in new[] { typeof(MmdbLocator).Assembly, typeof(MaxMind.Db.Reader).Assembly })
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                a => a.Name is "System.Net.NameResolution" or "System.Net.Sockets" or "System.Net.Http" or "System.Net.Requests");
        }
    }

    [Theory]
    [InlineData("1.2.3.0", "AA", "Country A", "Region A")]
    [InlineData("1.2.3.255", "AA", "Country A", "Region A")]
    [InlineData("::ffff:1.2.3.4", "AA", "Country A", "Region A")]
    [InlineData("1.2.4.1", "BB", "Country B", null)]
    [InlineData("2400:1234:ffff::1", "CC", "Country C", "Region C")]
    public async Task D3_ipv4_and_ipv6_are_found(string address, string code, string country, string? region)
    {
        await OpenAsync(Sample().ToArray());
        Assert.Equal(GeoLocation.Found(code, country, region), await LocateAsync(address));
    }

    [Theory]
    [InlineData("1.2.2.255", GeoState.NotFound)]
    [InlineData("2400:1235::1", GeoState.NotFound)]
    [InlineData("1.2.5.1", GeoState.NotFound)] // 有資料，但沒有國家或地區
    [InlineData("10.0.0.1", GeoState.PrivateAddress)]
    [InlineData("172.16.0.0", GeoState.PrivateAddress)]
    [InlineData("172.31.255.255", GeoState.PrivateAddress)]
    [InlineData("172.32.0.0", GeoState.NotFound)]
    [InlineData("192.168.1.1", GeoState.PrivateAddress)]
    [InlineData("fd00::1", GeoState.PrivateAddress)]
    [InlineData("0.0.0.0", GeoState.ReservedAddress)]
    [InlineData("100.64.0.1", GeoState.ReservedAddress)]
    [InlineData("100.128.0.0", GeoState.NotFound)]
    [InlineData("127.0.0.1", GeoState.ReservedAddress)]
    [InlineData("169.254.1.1", GeoState.ReservedAddress)]
    [InlineData("192.0.2.10", GeoState.ReservedAddress)]
    [InlineData("198.51.100.9", GeoState.ReservedAddress)]
    [InlineData("203.0.113.1", GeoState.ReservedAddress)]
    [InlineData("223.255.255.255", GeoState.NotFound)]
    [InlineData("224.0.0.1", GeoState.ReservedAddress)]
    [InlineData("255.255.255.255", GeoState.ReservedAddress)]
    [InlineData("::", GeoState.ReservedAddress)]
    [InlineData("::1", GeoState.ReservedAddress)]
    [InlineData("fe80::1", GeoState.ReservedAddress)]
    [InlineData("ff02::1", GeoState.ReservedAddress)]
    [InlineData("2001:db8::1", GeoState.ReservedAddress)]
    [InlineData("2002:102:304::1", GeoState.ReservedAddress)]
    public async Task D2_addresses_without_a_location_say_why(string address, GeoState state)
    {
        await OpenAsync(Sample().ToArray());
        Assert.Equal(Without(state), await LocateAsync(address));
    }

    [Fact]
    public async Task D2_only_the_judged_source_is_looked_up()
    {
        await OpenAsync(Sample().ToArray());
        var peer = IPAddress.Parse("1.2.4.1");
        Assert.Equal(A, await _locator.LocateAsync(ClientOrigin.Forwarded(peer, IPAddress.Parse("1.2.3.4")), default));
        foreach (var reason in Enum.GetValues<OriginUnknownReason>())
        {
            // 來源未知時不改查對端。
            var origin = ClientOrigin.Unknown(reason is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid ? null : peer, reason);
            Assert.Equal(Without(reason == OriginUnknownReason.PeerInvalid ? GeoState.InvalidAddress : GeoState.SourceUnknown),
                await _locator.LocateAsync(origin, default));
        }
    }

    [Fact]
    public async Task D3_an_ipv4_database_finds_no_ipv6()
    {
        var info = await OpenAsync(new MmdbWriter(4) { Type = "Clio-Country" }.Place("1.2.3.0/24", "AA", "Country A", "Region A").ToArray());
        Assert.Equal(4, info.IpVersion);
        Assert.Equal(A, await LocateAsync("1.2.3.4"));
        Assert.Equal(Without(GeoState.NotFound), await LocateAsync("2400:1234::1"));
    }

    [Fact]
    public async Task D3_a_failed_or_canceled_switch_keeps_the_database_in_use()
    {
        var good = Sample().ToArray();
        var info = await OpenAsync(good);
        foreach (var (content, failure) in new (byte[], GeoOpenFailure)[]
        {
            ([], GeoOpenFailure.InvalidFormat), ("not a database"u8.ToArray(), GeoOpenFailure.InvalidFormat),
            (good[..^40], GeoOpenFailure.InvalidFormat), (good[..(good.Length / 2)], GeoOpenFailure.InvalidFormat),
        })
        {
            var path = Write(content, "bad.mmdb");
            Assert.Equal(failure, (await _locator.OpenAsync(path, default)).Failure);
            AssertReleased(path);
        }

        Assert.Equal(GeoOpenFailure.FileNotFound, (await _locator.OpenAsync(Path.Combine(_root, "none.mmdb"), default)).Failure);
        Assert.Equal(GeoOpenFailure.FileNotFound, (await _locator.OpenAsync(Path.Combine(_root, "none", "x.mmdb"), default)).Failure);
        Assert.NotNull((await _locator.OpenAsync(_root, default)).Failure);

        var other = Write(Sample("Clio-Other-City").ToArray(), "other.mmdb");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _locator.OpenAsync(other, new(canceled: true)));
        AssertReleased(other);
        Assert.Equal(info, _locator.Current);
        Assert.Equal(A, await LocateAsync("1.2.3.4"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _locator.LocateAsync(ClientOrigin.Direct(IPAddress.Parse("1.2.3.4")), new(canceled: true)));
    }

    /// <summary>讀到一半才取消，仍須停止並釋放。以大檔案確保取消時尚未讀完。</summary>
    [Fact]
    public async Task D3_canceling_while_reading_releases_the_file()
    {
        var path = Path.Combine(_root, "large.mmdb");
        await using (var file = File.Create(path))
        {
            file.SetLength(MmdbLocator.MaxFileLength);
        }

        using var cancellation = new CancellationTokenSource();
        var opening = _locator.OpenAsync(path, cancellation.Token);
        await Task.Delay(20);
        Assert.False(opening.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        AssertReleased(path);

        await using (var file = File.OpenWrite(path))
        {
            file.SetLength(MmdbLocator.MaxFileLength + 1);
        }

        Assert.Equal(GeoOpenFailure.TooLarge, (await _locator.OpenAsync(path, default)).Failure);
        Assert.Null(_locator.Current);
    }

    [Fact]
    public async Task D3_the_file_can_be_removed_replaced_and_loaded_again()
    {
        await OpenAsync(Sample().ToArray());
        var path = Path.Combine(_root, "geo.mmdb");
        AssertReleased(path);
        File.Delete(path);
        Assert.Equal(A, await LocateAsync("1.2.3.4"));
        Assert.Equal(GeoOpenFailure.FileNotFound, (await _locator.OpenAsync(path, default)).Failure);
        Assert.Equal(A, await LocateAsync("1.2.3.4"));

        await OpenAsync(new MmdbWriter { Type = "Clio-New-City" }.Place("1.2.3.0/24", "DD", "Country D").ToArray());
        Assert.Equal("Clio-New-City", _locator.Current!.Type);
        Assert.Equal(GeoLocation.Found("DD", "Country D", null), await LocateAsync("1.2.3.4"));

        await _locator.DisposeAsync();
        Assert.Equal(Without(GeoState.Disabled), await LocateAsync("1.2.3.4"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => _locator.OpenAsync(path, default));
    }

    /// <summary>樹指向資料區之外時，啟用檢查就會拒絕。超出檢查範圍的損壞在查詢時回報失敗，其他位址不受影響。</summary>
    [Fact]
    public async Task D3_damage_found_later_fails_only_that_address()
    {
        var writer = new MmdbWriter();
        for (var i = 0; i < 1100; i++)
        {
            writer.Place($"1.{i / 256}.{i % 256}.0/24", "AA", "Country A", "Region A");
        }

        var start = writer.TreeLength + 16;
        writer.Place("9.9.9.0/24", "ZZ", "Country Z");
        var content = writer.ToArray();
        // 最後一筆的字典開頭改為無效的大小。
        var offset = content.AsSpan().IndexOf("ZZ"u8) - 1;
        content[offset] = 0x5E;
        await OpenAsync(content);
        Assert.True(offset > start);
        Assert.Equal(Without(GeoState.Failed), await LocateAsync("9.9.9.9"));
        Assert.Equal(A, await LocateAsync("1.2.3.4"));
    }

    /// <summary>以固定種子任意改寫位元組，任何結果都可以，但不能擲出例外。</summary>
    [Fact]
    public async Task D3_random_damage_never_throws()
    {
        var random = new Random(4);
        var good = Sample().ToArray();
        for (var i = 0; i < 2000; i++)
        {
            var content = (byte[])good.Clone();
            for (var n = random.Next(1, 6); n > 0; n--)
            {
                content[random.Next(content.Length)] = (byte)random.Next(256);
            }

            await _locator.OpenAsync(Write(content), default);
            foreach (var address in new[] { "1.2.3.4", "1.2.4.1", "2400:1234::1", "8.8.8.8" })
            {
                await LocateAsync(address);
            }
        }
    }

    [Fact]
    public async Task D3_lookups_stay_consistent_while_switching()
    {
        var first = Write(Sample().ToArray(), "1.mmdb");
        var second = Write(new MmdbWriter().Place("1.2.3.0/24", "DD", "Country D").ToArray(), "2.mmdb");
        await _locator.OpenAsync(first, default);
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                Assert.Contains((await LocateAsync("1.2.3.4")).CountryCode, new[] { "AA", "DD" });
            }
        })).ToArray();
        for (var i = 0; i < 50; i++)
        {
            Assert.Null((await _locator.OpenAsync(i % 2 == 0 ? second : first, default)).Failure);
        }

        await stop.CancelAsync();
        await Task.WhenAll(readers);
    }

    [Fact]
    public void D2_a_result_without_a_place_is_never_found()
    {
        Assert.Equal(Without(GeoState.NotFound), GeoLocation.Found(null, null, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => Without(GeoState.Found));
    }
}
