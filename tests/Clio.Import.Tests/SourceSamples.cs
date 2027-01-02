using Clio.Application;
using Clio.GeoIp.Tests;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>004E 的合成 Log 與地理資料庫。位置全部是虛構的。Clio.Desktop.Tests 也使用這份檔案。</summary>
internal static class SourceSamples
{
    private const string Chrome = "Mozilla/5.0+(Windows+NT+10.0;+Win64;+x64)+AppleWebKit/537.36+(KHTML,+like+Gecko)+Chrome/143.0.0.0+Safari/537.36";

    /// <summary>
    /// 可信代理為 10.0.0.0/8 時：第 2 行由代理轉送，第 3 行偽造轉送欄位，第 4 行的轉送欄位無效且裝置未知，
    /// 第 5 行直接連線且沒有裝置，第 6 行為解析問題，第 7 行來自私有網段。
    /// </summary>
    public static readonly string Log = $"""
        #Fields: date time c-ip cs-uri-stem sc-status cs(User-Agent) cs(Referer) X-Forwarded-For
        2026-08-01 06:00:00 10.0.0.2 /proxied 200 {Chrome}+{SampleLogs.Secret} https://user:{SampleLogs.Secret}@ref.example:8443/{SampleLogs.Secret}?q={SampleLogs.Secret} 1.2.3.4,+10.0.0.1
        2026-08-01 06:00:01 198.51.100.9 /forged 200 {Chrome} - 1.2.3.4
        2026-08-01 06:00:02 10.0.0.2 /unknown 500 {SampleLogs.Secret} {SampleLogs.Secret} {SampleLogs.Secret}
        2026-08-01 06:00:03 1.2.4.9 /direct 200 - https://ref.example/ -
        broken
        2026-08-01 06:00:04 192.168.1.5 /private 200 {Chrome} - -
        """;

    public static ProxySettings Proxies => ProxySettings.TryCreate(["10.0.0.0/8"], ["X-Forwarded-For"]).Settings!;

    public static byte[] Database(string type = "GeoLite2-City", string region = "Region A") => new MmdbWriter { Type = type }
        .Place("1.2.3.0/24", "AA", "Country A", region).Place("1.2.4.0/24", "BB", "Country B").ToArray();
}

internal sealed class FakeGeoPicker : IGeoDatabasePicker
{
    public string? Next { get; set; }

    public Task<string?> PickGeoDatabaseAsync() => Task.FromResult(Next);
}

/// <summary>延後交出結果。刻意不理會取消權杖，模擬晚到的回應。</summary>
internal sealed class GatedLocator(IGeoLocator inner) : IGeoLocator
{
    /// <summary>查詢結果交出前等待，參數為來源位址。</summary>
    public Func<string?, Task>? BeforeReply { get; set; }

    /// <summary>開啟檔案前等待。</summary>
    public Func<CancellationToken, Task>? BeforeOpen { get; set; }

    public List<string?> Located { get; } = [];

    public int Pending { get; private set; }

    public GeoDatabaseInfo? Current => inner.Current;

    public async Task<GeoOpenResult> OpenAsync(string path, CancellationToken cancellationToken)
    {
        if (BeforeOpen is { } wait)
        {
            await wait(cancellationToken);
        }

        return await inner.OpenAsync(path, cancellationToken);
    }

    public Task CloseAsync() => inner.CloseAsync();

    public Task<GeoLocation> LocateAsync(ClientOrigin origin, CancellationToken cancellationToken)
    {
        Located.Add(origin.Source);
        var result = inner.LocateAsync(origin, CancellationToken.None);
        return BeforeReply is { } wait ? ReplyAsync(wait(origin.Source), result) : result;
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    private async Task<GeoLocation> ReplyAsync(Task wait, Task<GeoLocation> result)
    {
        Pending++;
        try
        {
            await wait;
            return await result;
        }
        finally
        {
            Pending--;
        }
    }
}
