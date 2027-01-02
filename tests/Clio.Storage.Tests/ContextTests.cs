using System.Net;
using Clio.Application;

namespace Clio.Storage.Tests;

/// <summary>004A A2：每一種來源資訊都能原樣寫入並依 <see cref="EntryKey"/> 回查。</summary>
public sealed class ContextTests : StoreFixture
{
    [Fact]
    public async Task A2_every_context_reads_back_by_key()
    {
        var peer = IPAddress.Parse("10.0.0.2");
        RequestContext[] contexts =
        [
            RequestContext.None,
            new(ClientOrigin.Direct(IPAddress.Parse("2001:db8::1"))) { Device = DeviceInfo.Missing, Referer = RefererInfo.Missing },
            new(ClientOrigin.Forwarded(peer, IPAddress.Parse("192.0.2.10")))
            {
                Device = DeviceInfo.Known("Firefox", null, DeviceKind.Desktop),
                Referer = RefererInfo.Known("https://example.test:8443"),
            },
            .. Enum.GetValues<DeviceKind>().Select(k => new RequestContext(ClientOrigin.Direct(peer)) { Device = DeviceInfo.Known(null, "系統", k) }),
            .. Enum.GetValues<OriginUnknownReason>().Select(r => new RequestContext(ClientOrigin.Unknown(
                r is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid ? null : peer, r))
            {
                Device = DeviceInfo.Unknown,
                Referer = RefererInfo.Unknown,
            }),
        ];
        var requests = contexts.Select((c, i) => SampleData.Request(1, i + 2, null, "GET", "/", 200, null) with { Context = c }).ToArray();
        var session = await ImportAsync([SampleData.File(1, "a.log", SourceAttribution.Unknown, requests, [])]);

        foreach (var (index, expected) in contexts.Index())
        {
            var detail = await Store.GetRequestDetailAsync(new(session.Id, 1, index + 2), default);
            Assert.Equal(expected, detail!.Context);
        }
    }
}
