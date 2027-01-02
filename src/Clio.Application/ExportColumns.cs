using System.Globalization;

namespace Clio.Application;

/// <summary>允許匯出的欄位。不在這裡的內容無法選取。</summary>
public enum ExportField
{
    SourceId,
    Environment,
    Host,
    Site,
    FileName,
    LineNumber,
    TimeUtc,
    Method,
    UriStem,
    Status,
    SubStatus,
    Win32Status,
    TimeTaken,
    BytesSent,
    BytesReceived,
    PeerIp,
    SourceIp,
    OriginEvidence,
    OriginUnknownReason,
    DeviceState,
    Browser,
    OperatingSystem,
    DeviceKind,
    RefererState,
    RefererSite,
    IssueKind,
    IssueField,
}

/// <summary>欄位型別，格式寫入時據此決定表示方式。</summary>
public enum ExportValueType
{
    Text,

    /// <summary>64 位元整數。</summary>
    Integer,

    /// <summary>UTC ticks，精度 100 奈秒。</summary>
    Timestamp,
}

/// <summary>選取欄位時須提示的內容。</summary>
public enum ExportSensitivity
{
    None,

    /// <summary>檔名可能含個資。</summary>
    FileName,

    /// <summary>URI 可能含個資。</summary>
    Uri,

    /// <summary>完整 IP，首版不提供匿名化。</summary>
    IpAddress,

    /// <summary>由轉送標頭、User-Agent 或 Referer 衍生的資訊。</summary>
    SourceContext,
}

/// <summary>一個可匯出欄位的固定描述。</summary>
public sealed record ExportColumn
{
    /// <summary>請求的欄位。</summary>
    public static readonly IReadOnlyList<ExportColumn> ForRequests = Array.AsReadOnly<ExportColumn>(
    [
        .. Location(),
        new(ExportField.TimeUtc, "time_utc", ExportValueType.Timestamp),
        new(ExportField.Method, "method", ExportValueType.Text),
        new(ExportField.UriStem, "uri_stem", ExportValueType.Text, ExportSensitivity.Uri),
        new(ExportField.Status, "status", ExportValueType.Integer),
        new(ExportField.SubStatus, "sub_status", ExportValueType.Integer),
        new(ExportField.Win32Status, "win32_status", ExportValueType.Integer),
        new(ExportField.TimeTaken, "time_taken_ms", ExportValueType.Integer),
        new(ExportField.BytesSent, "bytes_sent", ExportValueType.Integer),
        new(ExportField.BytesReceived, "bytes_received", ExportValueType.Integer),
        new(ExportField.PeerIp, "peer_ip", ExportValueType.Text, ExportSensitivity.IpAddress),
        new(ExportField.SourceIp, "source_ip", ExportValueType.Text, ExportSensitivity.IpAddress),
        new(ExportField.OriginEvidence, "origin_evidence", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.OriginUnknownReason, "origin_unknown_reason", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.DeviceState, "device_state", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.Browser, "browser", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.OperatingSystem, "operating_system", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.DeviceKind, "device_kind", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.RefererState, "referer_state", ExportValueType.Text, ExportSensitivity.SourceContext),
        new(ExportField.RefererSite, "referer_site", ExportValueType.Text, ExportSensitivity.SourceContext),
    ]);

    /// <summary>解析問題的欄位。</summary>
    public static readonly IReadOnlyList<ExportColumn> ForIssues = Array.AsReadOnly<ExportColumn>(
    [
        .. Location(),
        new(ExportField.IssueKind, "issue_kind", ExportValueType.Text),
        new(ExportField.IssueField, "issue_field", ExportValueType.Text),
    ]);

    private ExportColumn(ExportField field, string name, ExportValueType type, ExportSensitivity sensitivity = ExportSensitivity.None) =>
        (Field, Name, Type, Sensitivity) = (field, name, type, sensitivity);

    public ExportField Field { get; }

    /// <summary>固定的輸出欄名，不隨介面語言改變。</summary>
    public string Name { get; }

    public ExportValueType Type { get; }

    public ExportSensitivity Sensitivity { get; }

    /// <summary>IP 與來源衍生資訊預設不選，須由使用者明確選取。</summary>
    public bool IsDefault => Sensitivity is not (ExportSensitivity.IpAddress or ExportSensitivity.SourceContext);

    private static ExportColumn[] Location() =>
    [
        new(ExportField.SourceId, "source_id", ExportValueType.Integer),
        new(ExportField.Environment, "environment", ExportValueType.Text),
        new(ExportField.Host, "host", ExportValueType.Text),
        new(ExportField.Site, "site", ExportValueType.Text),
        new(ExportField.FileName, "file_name", ExportValueType.Text, ExportSensitivity.FileName),
        new(ExportField.LineNumber, "line_number", ExportValueType.Integer),
    ];
}

/// <summary>一個已遮罩的值，尚未套用任何格式。預設值代表缺值，與 0 及空字串不同。</summary>
public readonly record struct ExportValue
{
    private readonly long _number;

    private ExportValue(ExportValueType type, string? text, long number) => (Type, Text, _number) = (type, text, number);

    /// <summary>缺值時為 <see langword="null"/>。</summary>
    public ExportValueType? Type { get; }

    public string? Text { get; }

    public long? Integer => Type == ExportValueType.Integer ? _number : null;

    public long? UtcTicks => Type == ExportValueType.Timestamp ? _number : null;

    public bool IsMissing => Type is null;

    /// <summary>
    /// 各格式與預覽共用的文字。時間為 UTC ISO 8601，固定七位小數，數值不依地區設定。缺值為 <see langword="null"/>。
    /// </summary>
    public string? ToText() => Type switch
    {
        ExportValueType.Integer => _number.ToString(CultureInfo.InvariantCulture),
        ExportValueType.Timestamp => new DateTime(_number, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
        _ => Text,
    };

    public static ExportValue Of(string? value) => value is null ? default : new(ExportValueType.Text, value, 0);

    public static ExportValue Of(long? value) => value is { } number ? new(ExportValueType.Integer, null, number) : default;

    public static ExportValue Of(DateTimeOffset? value) => value is { } time ? new(ExportValueType.Timestamp, null, time.UtcTicks) : default;
}

/// <summary>一列輸出，值的順序與 <see cref="ExportRequest.Columns"/> 相同，無法改寫。</summary>
public sealed class ExportRow
{
    internal ExportRow(ExportValue[] values) => Values = Array.AsReadOnly(values);

    public IReadOnlyList<ExportValue> Values { get; }
}
