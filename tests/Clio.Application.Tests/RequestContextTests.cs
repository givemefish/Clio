using System.Net;

namespace Clio.Application.Tests;

/// <summary>004A A1、A2：來源、裝置與來源站點的契約不接受互相矛盾或過多的內容。</summary>
public sealed class RequestContextTests
{
    private static readonly IPAddress Peer = IPAddress.Parse("10.0.0.2");

    [Fact]
    public void A1_origin_evidence_source_and_reason_agree()
    {
        var direct = ClientOrigin.Direct(Peer);
        Assert.Equal(("10.0.0.2", "10.0.0.2", OriginEvidence.DirectPeer, null), (direct.Peer, direct.Source, direct.Evidence, direct.UnknownReason));
        var forwarded = ClientOrigin.Forwarded(Peer, IPAddress.Parse("::ffff:192.0.2.10"));
        Assert.Equal(("10.0.0.2", "192.0.2.10", OriginEvidence.ForwardedChain, null),
            (forwarded.Peer, forwarded.Source, forwarded.Evidence, forwarded.UnknownReason));
        foreach (var reason in Enum.GetValues<OriginUnknownReason>())
        {
            var withoutPeer = reason is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid;
            var unknown = ClientOrigin.Unknown(withoutPeer ? null : Peer, reason);
            Assert.Equal((null, OriginEvidence.Unknown, reason), (unknown.Source, unknown.Evidence, unknown.UnknownReason));
            Assert.Throws<ArgumentException>(() => ClientOrigin.Unknown(withoutPeer ? Peer : null, reason));
        }

        Assert.Throws<ArgumentException>(() => ClientOrigin.Unknown(Peer, (OriginUnknownReason)99));
    }

    [Fact]
    public void A2_device_keeps_short_names_only()
    {
        Assert.Equal((DerivedState.Known, null, "Windows", null), Parts(DeviceInfo.Known(null, "Windows", null)));
        Assert.Equal(DerivedState.Known, DeviceInfo.Known(new('a', DeviceInfo.MaxNameLength), null, DeviceKind.Bot).State);
        Assert.Throws<ArgumentException>(() => DeviceInfo.Known(null, null, null));
        Assert.Throws<ArgumentException>(() => DeviceInfo.Known("", null, DeviceKind.Phone));
        Assert.Throws<ArgumentException>(() => DeviceInfo.Known(new('a', DeviceInfo.MaxNameLength + 1), null, null));
        Assert.Throws<ArgumentException>(() => DeviceInfo.Known(null, null, (DeviceKind)9));
        Assert.Distinct([DeviceInfo.NotDerived, DeviceInfo.Missing, DeviceInfo.Unknown]);

        static (DerivedState, string?, string?, DeviceKind?) Parts(DeviceInfo d) => (d.State, d.Browser, d.OperatingSystem, d.Kind);
    }

    [Theory]
    [InlineData("https://example.test")]
    [InlineData("http://example.test:8080")]
    [InlineData("https://[2001:db8::1]:8443")]
    public void A2_referer_accepts_a_site(string site) => Assert.Equal(site, RefererInfo.Known(site).Site);

    [Theory]
    [InlineData("https://example.test/SECRET")]
    [InlineData("https://example.test/")]
    [InlineData("https://example.test?SECRET")]
    [InlineData("https://example.test#SECRET")]
    [InlineData("https://user:SECRET@example.test")]
    [InlineData("https://example.test:443")]
    [InlineData("ftp://example.test")]
    [InlineData("SECRET")]
    public void A2_referer_refuses_anything_more_without_repeating_it(string site) =>
        Assert.DoesNotContain("SECRET", Assert.Throws<ArgumentException>(() => RefererInfo.Known(site)).ToString());
}
