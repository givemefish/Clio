using Clio.Application;

namespace Clio.Presentation;

/// <summary>匯出畫面的文字。</summary>
internal static class ExportText
{
    public static string Label(ExportField field) => field switch
    {
        ExportField.SourceId => "來源編號",
        ExportField.Environment => "環境",
        ExportField.Host => "主機",
        ExportField.Site => "站台",
        ExportField.FileName => "檔名",
        ExportField.LineNumber => "行號",
        ExportField.TimeUtc => "時間（UTC）",
        ExportField.Method => "方法",
        ExportField.UriStem => "URL 路徑",
        ExportField.Status => "HTTP 狀態",
        ExportField.SubStatus => "子狀態碼",
        ExportField.Win32Status => "Win32 狀態碼",
        ExportField.TimeTaken => "耗時（ms）",
        ExportField.BytesSent => "送出位元組",
        ExportField.BytesReceived => "收到位元組",
        ExportField.PeerIp => "對端 IP",
        ExportField.SourceIp => "推估來源 IP",
        ExportField.OriginEvidence => "來源判讀依據",
        ExportField.OriginUnknownReason => "來源未知原因",
        ExportField.DeviceState => "裝置判讀狀態",
        ExportField.Browser => "瀏覽器",
        ExportField.OperatingSystem => "作業系統",
        ExportField.DeviceKind => "裝置類型",
        ExportField.RefererState => "Referer 判讀狀態",
        ExportField.RefererSite => "Referer 站點",
        ExportField.IssueKind => "問題類別",
        ExportField.IssueField => "相關欄位",
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    public static string Sensitive(ExportSensitivity sensitivity) => sensitivity switch
    {
        ExportSensitivity.FileName => "檔名",
        ExportSensitivity.Uri => "URL 路徑",
        ExportSensitivity.IpAddress => "完整 IP（不會匿名化）",
        ExportSensitivity.SourceContext => "來源、裝置與 Referer 資訊",
        _ => "",
    };

    public static string Format(ExportFormat format) => format switch
    {
        ExportFormat.Csv => "UTF-8 編碼，缺值留空。可能被試算表當成公式的文字，開頭會加上單引號，因此與下方預覽略有不同。",
        ExportFormat.Json => "UTF-8 編碼，缺值為 null。",
        _ => "缺值留空。時間與超過 15 位的整數以文字保存。超過 1,048,575 筆時會分成多張工作表。",
    };

    public static string Failure(ExportFailureReason reason) => reason switch
    {
        ExportFailureReason.DestinationExists => "這個位置已經有同名檔案，請重新選擇位置並確認取代。",
        ExportFailureReason.DestinationProtected => Protected,
        ExportFailureReason.DestinationInUse => "目的檔正由其他程式使用，請關閉該程式後重試。",
        ExportFailureReason.DirectoryNotFound => "找不到目的資料夾，請重新選擇位置。",
        ExportFailureReason.AccessDenied => "沒有寫入權限，或目的檔為唯讀，請重新選擇位置。",
        ExportFailureReason.DiskFull => "磁碟空間不足，請清出空間後重試。",
        ExportFailureReason.WriteFailure => "無法寫入檔案，請確認磁碟或網路連線後重試。",
        ExportFailureReason.QueryFailure => "無法讀取匯入結果，請重試。",
        ExportFailureReason.CellTooLong => "有文字超過 Excel 單一儲存格的 32,767 字元上限，無法存成 XLSX。請改用 CSV 或 JSON。",
        _ => "發生未預期的錯誤，請重試。",
    };

    public const string Protected = "這是輸入的記錄檔，或 Clio 自己的資料，不能覆寫。請選擇其他位置。";

    /// <summary>以相同的要求與位置再試一次是否有機會成功。</summary>
    public static bool CanRetry(ExportFailureReason reason) => reason is not (
        ExportFailureReason.DestinationExists or ExportFailureReason.DestinationProtected or ExportFailureReason.CellTooLong);
}
