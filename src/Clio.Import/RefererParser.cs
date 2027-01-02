using Clio.Application;

namespace Clio.Import;

/// <summary>由 Referer 取出 scheme、host 與非預設 port，其餘內容在此捨棄。</summary>
internal static class RefererParser
{
    /// <summary>DNS 名稱的長度上限。</summary>
    private const int MaxHostLength = 253;

    public static RefererInfo Parse(string? value)
    {
        if (value is null)
        {
            return RefererInfo.Missing;
        }

        var scheme = value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https://"
            : value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "http://"
            : null;
        if (scheme is null)
        {
            return RefererInfo.Unknown;
        }

        // 只看 host 所在的範圍，路徑與查詢再長也不影響。帳密在最後一個 @ 之前。
        var authority = value.AsSpan(scheme.Length);
        var end = authority.IndexOfAny('/', '?', '#');
        authority = end < 0 ? authority : authority[..end];
        if (authority.Contains('\\'))
        {
            // 瀏覽器視反斜線為路徑的開始，其他程式則可能視為帳號的一部分，無法確定 host。
            return RefererInfo.Unknown;
        }

        authority = authority[(authority.LastIndexOf('@') + 1)..];

        // 瀏覽器送出的 host 已轉為 ASCII。其他字元，例如跳脫字元，可能讓不同程式看到不同的 host。
        if (authority.Length > MaxHostLength + ":65535".Length
            || authority.ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.-_:[]")
            || !Uri.TryCreate($"{scheme}{authority}", UriKind.Absolute, out var uri)
            || uri.Host.Length is 0 or > MaxHostLength
            || !IsPlainHost(uri, authority))
        {
            return RefererInfo.Unknown;
        }

        return RefererInfo.Known(uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped));
    }

    /// <summary>系統會把 <c>1</c> 或 <c>0x7f.1</c> 改寫為其他 IP，只接受原本就是完整寫法的位址。</summary>
    private static bool IsPlainHost(Uri uri, ReadOnlySpan<char> authority) => uri.HostNameType switch
    {
        UriHostNameType.Dns or UriHostNameType.IPv6 => true,
        UriHostNameType.IPv4 => authority.StartsWith(uri.Host) && (authority.Length == uri.Host.Length || authority[uri.Host.Length] == ':'),
        _ => false,
    };
}
