using System.Net;
using System.Net.Sockets;
using Clio.Application;

namespace Clio.GeoIp;

/// <summary>依 IANA 的特殊用途位址登記分類。位址須先經 <see cref="IpText"/> 正規化。</summary>
internal static class AddressRanges
{
    private static readonly IPNetwork[] Private = Parse("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7");

    private static readonly IPNetwork[] Reserved = Parse(
        "0.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24",
        "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
        // 2001::/23 含 Teredo 與 ORCHID，2002::/16 為 6to4，位址都不代表實際位置。
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20");

    /// <summary>目前分配給公開網路的 IPv6 都在此範圍。</summary>
    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    /// <returns>公開位址為 <see langword="null"/>。</returns>
    public static GeoState? Classify(IPAddress address) =>
        Private.Any(n => n.Contains(address)) ? GeoState.PrivateAddress
        : Reserved.Any(n => n.Contains(address))
            || (address.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(address)) ? GeoState.ReservedAddress
        : null;

    private static IPNetwork[] Parse(params string[] networks) => [.. networks.Select(n => IPNetwork.Parse(n))];
}
