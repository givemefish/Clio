namespace Clio.Application;

/// <summary>
/// 預覽與實際輸出共用的投影。只讀取允許清單中的結構化值，
/// 不讀取 <see cref="RequestDetail.Fields"/> 與未經驗證的 <see cref="RequestDetail.ClientIp"/>。
/// </summary>
public sealed class ExportProjection
{
    /// <summary>解析器會回報的數值欄名。其他名稱來自檔案內容，不輸出。</summary>
    private static readonly HashSet<string> SafeIssueFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "sc-status", "sc-substatus", "sc-win32-status", "sc-bytes", "cs-bytes", "time-taken",
    };

    private readonly ExportRequest _request;
    private readonly Dictionary<int, SourceSummary> _sources;

    /// <param name="request">匯出要求。</param>
    /// <param name="session">要求所指的工作階段。</param>
    /// <exception cref="ArgumentException">工作階段與要求不符。</exception>
    public ExportProjection(ExportRequest request, SessionSummary session)
    {
        if (session.Id != request.Scope.Session)
        {
            throw new ArgumentException("工作階段與匯出要求不符。", nameof(session));
        }

        _request = request;
        _sources = session.Sources.ToDictionary(s => s.SourceId);
    }

    public ExportRow Project(RequestDetail row) =>
        _request.Scope is ExportScope.RequestScope
            ? Project(row.Summary.Key, f => Value(f, row))
            : throw new InvalidOperationException("匯出要求的資料集不是請求。");

    public ExportRow Project(IssueSummary row) =>
        _request.Scope is ExportScope.IssueScope
            ? Project(row.Key, f => Value(f, row))
            : throw new InvalidOperationException("匯出要求的資料集不是解析問題。");

    private ExportRow Project(EntryKey key, Func<ExportField, ExportValue> value)
    {
        if (key.Session != _request.Scope.Session || !_sources.TryGetValue(key.SourceId, out var source))
        {
            throw new ArgumentException("資料列不屬於匯出的工作階段。", nameof(key));
        }

        var values = new ExportValue[_request.Columns.Count];
        for (var index = 0; index < values.Length; index++)
        {
            var field = _request.Columns[index].Field;
            values[index] = field switch
            {
                ExportField.SourceId => ExportValue.Of((long?)key.SourceId),
                ExportField.Environment => ExportValue.Of(source.Attribution.Environment),
                ExportField.Host => ExportValue.Of(source.Attribution.Host),
                ExportField.Site => ExportValue.Of(source.Attribution.Site),
                ExportField.FileName => ExportValue.Of(source.DisplayName),
                ExportField.LineNumber => ExportValue.Of((long?)key.LineNumber),
                _ => value(field),
            };
        }

        return new(values);
    }

    private static ExportValue Value(ExportField field, RequestDetail row)
    {
        var (origin, device, referer) = (row.Context.Origin, row.Context.Device, row.Context.Referer);
        return field switch
        {
            ExportField.TimeUtc => ExportValue.Of(row.Summary.TimeUtc),
            ExportField.Method => ExportValue.Of(row.Summary.Method),
            ExportField.UriStem => ExportValue.Of(row.Summary.UriStem),
            ExportField.Status => ExportValue.Of(row.Summary.Status),
            ExportField.SubStatus => ExportValue.Of(row.SubStatus),
            ExportField.Win32Status => ExportValue.Of(row.Win32Status),
            ExportField.TimeTaken => ExportValue.Of(row.Summary.TimeTakenMilliseconds),
            ExportField.BytesSent => ExportValue.Of(row.BytesSent),
            ExportField.BytesReceived => ExportValue.Of(row.BytesReceived),
            ExportField.PeerIp => ExportValue.Of(origin.Peer),
            ExportField.SourceIp => ExportValue.Of(origin.Source),
            ExportField.OriginEvidence => ExportValue.Of(Code(origin.Evidence)),
            ExportField.OriginUnknownReason => ExportValue.Of(origin.UnknownReason is { } reason ? Code(reason) : null),
            ExportField.DeviceState => ExportValue.Of(Code(device.State)),
            ExportField.Browser => ExportValue.Of(device.Browser),
            ExportField.OperatingSystem => ExportValue.Of(device.OperatingSystem),
            ExportField.DeviceKind => ExportValue.Of(device.Kind is { } kind ? Code(kind) : null),
            ExportField.RefererState => ExportValue.Of(Code(referer.State)),
            ExportField.RefererSite => ExportValue.Of(referer.Site),
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
    }

    private static ExportValue Value(ExportField field, IssueSummary row) => field switch
    {
        ExportField.IssueKind => ExportValue.Of(Code(row.Kind)),
        ExportField.IssueField => ExportValue.Of(row.FieldName is { } name && SafeIssueFields.Contains(name) ? name : null),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    // 代碼是輸出格式的一部分，逐一寫明，重新命名列舉時不會改變。
    private static string Code(OriginEvidence value) => value switch
    {
        OriginEvidence.Unknown => "unknown",
        OriginEvidence.DirectPeer => "direct_peer",
        OriginEvidence.ForwardedChain => "forwarded_chain",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static string Code(OriginUnknownReason value) => value switch
    {
        OriginUnknownReason.PeerMissing => "peer_missing",
        OriginUnknownReason.PeerInvalid => "peer_invalid",
        OriginUnknownReason.ForwardedFieldNotConfigured => "forwarded_field_not_configured",
        OriginUnknownReason.ForwardedFieldMissing => "forwarded_field_missing",
        OriginUnknownReason.ForwardedFieldDuplicated => "forwarded_field_duplicated",
        OriginUnknownReason.ForwardedValueMissing => "forwarded_value_missing",
        OriginUnknownReason.ForwardedValueTooLong => "forwarded_value_too_long",
        OriginUnknownReason.TooManyHops => "too_many_hops",
        OriginUnknownReason.EmptyHop => "empty_hop",
        OriginUnknownReason.InvalidHop => "invalid_hop",
        OriginUnknownReason.AllHopsTrusted => "all_hops_trusted",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static string Code(DerivedState value) => value switch
    {
        DerivedState.NotDerived => "not_derived",
        DerivedState.Missing => "missing",
        DerivedState.Unknown => "unknown",
        DerivedState.Known => "known",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static string Code(DeviceKind value) => value switch
    {
        DeviceKind.Desktop => "desktop",
        DeviceKind.Phone => "phone",
        DeviceKind.Tablet => "tablet",
        DeviceKind.Bot => "bot",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static string Code(IssueKind value) => value switch
    {
        IssueKind.MissingFieldsDirective => "missing_fields_directive",
        IssueKind.InvalidFieldsDirective => "invalid_fields_directive",
        IssueKind.FieldCountMismatch => "field_count_mismatch",
        IssueKind.InvalidNumber => "invalid_number",
        IssueKind.InvalidDateTime => "invalid_date_time",
        IssueKind.LineTooLong => "line_too_long",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}
