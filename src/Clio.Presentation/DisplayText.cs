using System.Globalization;
using Clio.Application;

namespace Clio.Presentation;

/// <summary>契約值轉為畫面文字。</summary>
internal static class DisplayText
{
    public const string NotRecorded = "未記錄";
    public const string UnknownEnvironment = "未指定環境";
    public const string UnknownHost = "未指定主機";
    public const string UnknownSite = "未指定站台";
    public const string Masked = "••••";

    public static string Text(string? value) => string.IsNullOrEmpty(value) ? NotRecorded : value;

    public static string Plain(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? NotRecorded;

    public static string Grouped(long? value, string unit = "") =>
        value is { } number ? number.ToString("N0", CultureInfo.InvariantCulture) + unit : NotRecorded;

    public static string Time(DateTimeOffset? utc, TimeZoneInfo zone, bool withOffset = false) =>
        utc is { } time
            ? TimeZoneInfo.ConvertTime(time, zone).ToString(
                withOffset ? "yyyy-MM-dd HH:mm:ss 'UTC'zzz" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : NotRecorded;

    public static string Skip(SkipReason reason) => reason switch
    {
        SkipReason.NotLogFile => "不是 .log 檔案",
        SkipReason.Duplicate => "重複選取",
        SkipReason.Subfolder => "已關閉遞迴搜尋",
        SkipReason.DirectoryLink => "不讀取目錄連結",
        SkipReason.NotFound => "找不到檔案",
        SkipReason.AccessDenied => "沒有讀取權限",
        SkipReason.FileLink => "不讀取檔案連結",
        SkipReason.FileInUse => "檔案正由其他程式使用",
        SkipReason.Unreadable => "無法讀取檔案",
        _ => "無法使用",
    };

    public static string Evidence(SourceAttribution value)
    {
        var text = value.Evidence switch
        {
            HostEvidence.Manual => value.Host is null ? "手動清空" : "手動指定",
            HostEvidence.ComputerName => "s-computername",
            HostEvidence.FolderRule => "資料夾規則",
            HostEvidence.UncServer => "UNC 主機（推估）",
            HostEvidence.ServerIpMap => "IP 對照",
            _ => "無法辨識",
        };
        return WithSite(text, value);
    }

    /// <summary>主機依據之後附上衝突與站台來源。</summary>
    public static string WithSite(string text, SourceAttribution value) =>
        text + (value.HasConflict ? "，主機名稱衝突" : "") + (value.HasSiteConflict ? "，站台名稱衝突" : "")
        + (value.IsSiteFromRule ? "，站台套用已儲存的規則" : "");

    /// <summary>匯入後的歸屬與確認時不同之處。</summary>
    public static string Change(SourceAttribution before, SourceAttribution after)
    {
        var host = after.HasConflict && !before.HasConflict
            ? after.Host is null ? "主機名稱衝突，目前未指定主機" : $"主機名稱衝突，仍採用 {after.Host}"
            : after.Host != before.Host ? $"主機改為 {after.Host ?? UnknownHost}" : null;
        var site = after.HasSiteConflict && !before.HasSiteConflict
            ? after.Site is null ? "站台名稱衝突，目前未指定站台" : $"站台名稱衝突，仍採用 {after.Site}"
            : after.Site != before.Site ? $"站台改為 {after.Site ?? UnknownSite}" + (after.IsSiteFromRule ? "，套用已儲存的規則" : "")
            : after.IsSiteFromRule == before.IsSiteFromRule ? null
            : after.IsSiteFromRule ? "站台改為套用已儲存的規則" : "站台不再套用已儲存的規則，名稱相同";
        return string.Join("；", new[] { host, site }.OfType<string>());
    }

    public static string Failure(ImportFailureReason reason) => reason switch
    {
        ImportFailureReason.FileNotFound => "檔案已移動或刪除。請重新選擇檔案。",
        ImportFailureReason.AccessDenied => "沒有讀取權限。請確認檔案權限後重試。",
        ImportFailureReason.FileInUse => "檔案正由其他程式使用。請關閉該程式後重試。",
        ImportFailureReason.ReadFailure => "無法讀取檔案。請確認磁碟或網路連線後重試。",
        ImportFailureReason.DiskFull => "磁碟空間不足。請清出空間後重試。",
        ImportFailureReason.StorageFailure => "無法寫入暫存資料。請重試。",
        _ => "發生未預期的錯誤。請重試或改選其他檔案。",
    };

    public static (string Title, string Explanation) Issue(IssueKind kind) => kind switch
    {
        IssueKind.MissingFieldsDirective => ("缺少欄位定義", "這一行之前沒有有效的 #Fields 定義，無法判斷各欄的意義。"),
        IssueKind.InvalidFieldsDirective => ("欄位定義無效", "#Fields 沒有欄名或欄名重複，後續資料列要等到下一份有效定義才能解析。"),
        IssueKind.FieldCountMismatch => ("欄位數量不符", "這一行的欄位數與目前的 #Fields 定義不同。"),
        IssueKind.InvalidNumber => ("數值格式錯誤", "數值欄位含有無效字元或超出範圍。"),
        IssueKind.InvalidDateTime => ("日期時間格式錯誤", "日期與時間無法組成有效的 UTC 時間。"),
        IssueKind.LineTooLong => ("單行過長", "這一行超過長度上限。"),
        _ => ("無法解析", "這一行無法解析。"),
    };
}
