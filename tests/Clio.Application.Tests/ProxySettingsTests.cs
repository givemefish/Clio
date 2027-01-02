using System.Net;

namespace Clio.Application.Tests;

/// <summary>004A A1：可信代理設定與位址正規化。</summary>
public sealed class ProxySettingsTests
{
    private static ProxySettings Create(string[] networks, params string[] fields)
    {
        var (settings, errors) = ProxySettings.TryCreate(networks, fields);
        Assert.Empty(errors);
        return settings!;
    }

    private static bool Trusts(string network, string address)
    {
        Assert.True(IpText.TryParse(address, out var parsed));
        return Create([network]).IsTrusted(parsed);
    }

    [Theory]
    [InlineData("192.0.2.10", "192.0.2.10")]
    [InlineData("2001:DB8:0:0::1", "2001:db8::1")]
    [InlineData("::ffff:192.0.2.10", "192.0.2.10")]
    [InlineData("::ffff:c000:20a", "192.0.2.10")]
    public void A1_addresses_have_one_form(string text, string expected)
    {
        Assert.True(IpText.TryParse(text, out var address));
        Assert.Equal(expected, address.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("1")]
    [InlineData("10.1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("010.0.0.1")]
    [InlineData("256.0.0.1")]
    [InlineData(" 10.0.0.1")]
    [InlineData("10.0.0.1:80")]
    [InlineData("[::1]")]
    [InlineData("[::1]:80")]
    [InlineData("::1%3")]
    [InlineData("localhost")]
    public void A1_other_address_forms_are_refused(string? text) => Assert.False(IpText.TryParse(text, out _));

    [Theory]
    [InlineData("10.0.0.0/8", "10.0.0.0", "10.255.255.255", "9.255.255.255", "11.0.0.0")]
    [InlineData("192.0.2.128/25", "192.0.2.128", "192.0.2.255", "192.0.2.127", "192.0.3.0")]
    [InlineData("192.0.2.10/32", "192.0.2.10", "::ffff:192.0.2.10", "192.0.2.9", "192.0.2.11")]
    [InlineData("::ffff:10.0.0.0/104", "10.0.0.0", "::ffff:10.255.255.255", "9.255.255.255", "11.0.0.0")]
    [InlineData("2001:db8::/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff", "2001:db7:ffff::", "2001:db9::")]
    [InlineData("2001:db8::1/128", "2001:db8::1", "2001:DB8:0::1", "2001:db8::", "2001:db8::2")]
    public void A1_network_edges(string network, string first, string last, string before, string after)
    {
        Assert.True(Trusts(network, first));
        Assert.True(Trusts(network, last));
        Assert.False(Trusts(network, before));
        Assert.False(Trusts(network, after));
    }

    [Theory]
    [InlineData("0.0.0.0/0", "192.0.2.1", true)]
    [InlineData("0.0.0.0/0", "2001:db8::1", false)]
    [InlineData("::/0", "2001:db8::1", true)]
    [InlineData("::/0", "192.0.2.1", false)]
    public void A1_address_families_stay_apart(string network, string address, bool trusted) =>
        Assert.Equal(trusted, Trusts(network, address));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("10.0.0.0")]
    [InlineData("10.0.0.0/")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0.0/08")]
    [InlineData("10.0.0.0/-1")]
    [InlineData("10.0.0.0/255.0.0.0")]
    [InlineData("10.0.0.0/8/8")]
    [InlineData("10.0.0.1/8")]
    [InlineData("10/8")]
    [InlineData("2001:db8::/129")]
    [InlineData("2001:db8::1/64")]
    [InlineData("::ffff:10.0.0.0/95")]
    [InlineData("proxy.example.test/8")]
    public void A1_invalid_networks_are_refused(string? network)
    {
        var (settings, errors) = ProxySettings.TryCreate(["10.0.0.0/8", network], []);
        Assert.Null(settings);
        Assert.Equal([new(ProxySettingsErrorKind.InvalidNetwork, 1)], errors);
    }

    [Fact]
    public void A1_field_names_are_checked_at_the_length_limit()
    {
        Create([], new string('a', ProxySettings.MaxFieldNameLength));
        var (settings, errors) = ProxySettings.TryCreate(
            ["bad"], ["X-Forwarded-For", "", null, "a b", "#Fields:", "a\tb", new('a', ProxySettings.MaxFieldNameLength + 1)]);
        Assert.Null(settings);
        Assert.Equal(
            [new(ProxySettingsErrorKind.InvalidNetwork, 0), .. Enumerable.Range(1, 6).Select(i => new ProxySettingsError(ProxySettingsErrorKind.InvalidFieldName, i))],
            errors);
    }

    [Fact]
    public void A1_counts_are_limited()
    {
        string[] networks = [.. Enumerable.Range(0, ProxySettings.MaxNetworks).Select(i => $"10.0.{i}.0/24")];
        string[] fields = [.. Enumerable.Range(0, ProxySettings.MaxFields).Select(i => $"f{i}")];
        Assert.Equal((ProxySettings.MaxNetworks, ProxySettings.MaxFields),
            (Create(networks, fields).TrustedNetworks.Count, Create(networks, fields).ForwardedFields.Count));
        var (settings, errors) = ProxySettings.TryCreate([.. networks, "192.0.2.0/24", "bad"], [.. fields, "one", "two"]);
        Assert.Null(settings);
        Assert.Equal([new(ProxySettingsErrorKind.TooManyNetworks, 256), new(ProxySettingsErrorKind.TooManyFields, 16)], errors);
    }

    [Fact]
    public void A1_settings_are_snapshots_and_compare_by_content()
    {
        string[] networks = ["10.0.0.0/8", "2001:db8::/32", " 10.0.0.0/8 "];
        string[] fields = ["X-Forwarded-For", "x-forwarded-for", "XFF"];
        var settings = Create(networks, fields);
        networks[0] = "192.0.2.0/24";
        fields[0] = "other";
        Assert.Equal([IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("2001:db8::/32")], settings.TrustedNetworks);
        Assert.Equal(2, settings.ForwardedFields.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<IPNetwork>)settings.TrustedNetworks)[0] = default);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)settings.ForwardedFields)[0] = "x");

        var same = Create(["2001:DB8::/32", "::ffff:10.0.0.0/104"], "xff", "X-FORWARDED-FOR");
        Assert.Equal(settings, same);
        Assert.Equal(settings.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(settings, Create(["10.0.0.0/8"], "XFF", "X-Forwarded-For"));
        Assert.NotEqual(settings, Create(["10.0.0.0/8", "2001:db8::/32"], "XFF"));
        Assert.Equal(ProxySettings.Empty, Create([]));
    }
}
