using Clio.Application;

namespace Clio.Import;

/// <summary>
/// 以固定順序的內建規則推估裝置，每組規則採用第一個相符的項目。修改規則或順序時須遞增 <see cref="RulesVersion"/>。
/// 只傳回規則中的名稱，不會傳回 User-Agent 的任何片段。
/// </summary>
public sealed class RuleDeviceDetector : IDeviceDetector
{
    /// <summary>超過此長度（字元）視為無法辨識。</summary>
    public const int MaxLength = 2048;

    /// <summary>爬蟲、監測服務與程式用戶端。另外以 <see cref="BotEndings"/> 結尾的字也視為 bot。</summary>
    private static readonly string[] Bots =
    [
        "Slurp", "facebookexternalhit", "HeadlessChrome", "ELB-HealthChecker", "GoogleHC", "Pingdom",
        "curl/", "Wget/", "python-requests/", "Python-urllib/", "Go-http-client/", "Java/", "Apache-HttpClient/", "libwww-perl/",
        "PostmanRuntime/", "axios/", "node-fetch", "WindowsPowerShell/", "PowerShell/",
    ];

    private static readonly string[] BotEndings = ["bot", "spider", "crawler"];

    /// <summary>許多瀏覽器同時宣告 Chrome 與 Safari，因此較特定的名稱在前。</summary>
    private static readonly (string Token, string Name)[] Browsers =
    [
        ("Line/", "LINE"), ("FBAN/", "Facebook"), ("FBAV/", "Facebook"),
        ("Edg/", "Edge"), ("EdgA/", "Edge"), ("EdgiOS/", "Edge"), ("Edge/", "Edge"),
        ("OPR/", "Opera"), ("OPT/", "Opera"), ("OPiOS/", "Opera"), ("Opera", "Opera"),
        ("SamsungBrowser/", "Samsung Internet"), ("Vivaldi/", "Vivaldi"), ("YaBrowser/", "Yandex"), ("UCBrowser/", "UC Browser"),
        ("MSIE", "Internet Explorer"), ("Trident/", "Internet Explorer"),
        ("Firefox/", "Firefox"), ("FxiOS/", "Firefox"),
        ("CriOS/", "Chrome"), ("Chromium/", "Chromium"), ("Chrome/", "Chrome"),
    ];

    /// <summary>Windows Phone 會宣告 Android 與 iPhone，iPhone 與 iPad 會宣告 Mac OS X，Android 會宣告 Linux。</summary>
    private static readonly (string Token, string Name, DeviceKind? Kind)[] Systems =
    [
        ("Windows Phone", "Windows Phone", DeviceKind.Phone),
        ("iPad", "iPadOS", DeviceKind.Tablet),
        ("iPhone", "iOS", DeviceKind.Phone), ("iPod", "iOS", DeviceKind.Phone),
        ("Android", Android, null),
        ("CrOS", "ChromeOS", DeviceKind.Desktop),
        ("Tizen", "Tizen", null),
        ("Windows", "Windows", DeviceKind.Desktop),
        ("Macintosh", "macOS", DeviceKind.Desktop), ("Mac OS X", "macOS", DeviceKind.Desktop),
        ("Linux", "Linux", DeviceKind.Desktop),
    ];

    private const string Android = "Android";

    public int RulesVersion => 1;

    public DeviceInfo Detect(string userAgent)
    {
        if (userAgent.Length > MaxLength)
        {
            return DeviceInfo.Unknown;
        }

        // IIS 以 + 取代空白。
        var text = userAgent.Replace('+', ' ');

        // bot 常模擬一般瀏覽器，所宣告的瀏覽器與作業系統沒有意義。
        if (BotEndings.Any(e => HasEnding(text, e)) || Bots.Any(b => Has(text, b)))
        {
            return DeviceInfo.Known(null, null, DeviceKind.Bot);
        }

        var (_, system, kind) = Systems.FirstOrDefault(s => Has(text, s.Token));
        if (Has(text, "TV") || Has(text, "SMART-TV") || Has(text, "SmartTV"))
        {
            kind = null;
        }
        else if (system == Android)
        {
            kind = Has(text, "Mobile") ? DeviceKind.Phone : DeviceKind.Tablet;
        }

        var browser = Browsers.FirstOrDefault(b => Has(text, b.Token)).Name;

        // 舊版 Android 內建瀏覽器也宣告 Version 與 Safari。
        if (browser is null && system != Android && Has(text, "Version/") && Has(text, "Safari/"))
        {
            browser = "Safari";
        }

        return browser is null && system is null ? DeviceInfo.Unknown : DeviceInfo.Known(browser, system, kind);
    }

    /// <summary>不分大小寫，且須由字首開始，避免 <c>Pipeline/</c> 相符於 <c>Line/</c>。</summary>
    private static bool Has(string text, string token)
    {
        for (var index = 0; (index = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase)) >= 0; index++)
        {
            var end = index + token.Length;
            if ((index == 0 || !char.IsAsciiLetterOrDigit(text[index - 1]))
                && (!char.IsAsciiLetter(token[^1]) || end == text.Length || !char.IsAsciiLetter(text[end])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>例如 <c>Googlebot/2.1</c> 與 <c>AdsBot-Google</c>。CUBOT 是手機品牌。</summary>
    private static bool HasEnding(string text, string ending)
    {
        for (var index = 0; (index = text.IndexOf(ending, index, StringComparison.OrdinalIgnoreCase)) >= 0; index++)
        {
            var end = index + ending.Length;
            if ((end == text.Length || !char.IsAsciiLetter(text[end]))
                && !text[..index].EndsWith("cu", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
