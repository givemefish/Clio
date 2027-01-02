using Clio.Application;
using Clio.W3c;

namespace Clio.Import;

/// <summary>把解析結果轉為儲存契約，同時套用遮罩。未列在允許清單的欄位只留名稱。</summary>
internal sealed class RowMapper(SessionId session, int sourceId, ProxySettings proxySettings, IDeviceDetector devices)
{
    private static readonly HashSet<string> VisibleFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "date", "time", "cs-method", "cs-uri-stem", "sc-status", "sc-substatus", "sc-win32-status",
        "sc-bytes", "cs-bytes", "time-taken", "c-ip", "s-computername", "s-sitename",
    };

    private readonly ContextDeriver _context = new(proxySettings, devices);
    private IReadOnlyList<string>? _names;
    private bool[] _visible = [];

    public (RequestDetail Row, long EstimatedBytes) Map(W3cLogEntry entry)
    {
        // 同一份 #Fields 的資料列共用同一個欄名清單。
        if (!ReferenceEquals(entry.FieldNames, _names))
        {
            _names = entry.FieldNames;
            _visible = [.. _names.Select(VisibleFields.Contains)];
        }

        var fields = new RawField[_names.Count];
        var bytes = 256L;
        for (var index = 0; index < fields.Length; index++)
        {
            var value = entry.GetRawValue(_names[index]);
            if (!_visible[index] && value != "-")
            {
                value = null;
            }

            fields[index] = new(_names[index], value);
            bytes += 64 + 2L * (value?.Length ?? 0);
        }

        return (new(
            new(new(session, sourceId, entry.LineNumber), entry.Timestamp, entry.GetValue("cs-method"),
                entry.GetValue("cs-uri-stem"), entry.Status, entry.TimeTakenMilliseconds),
            entry.SubStatus, entry.Win32Status, entry.GetValue("c-ip"), entry.BytesSent, entry.BytesReceived, fields)
        {
            Context = _context.Derive(entry),
        }, bytes);
    }

    public IssueSummary Map(W3cParseError error) =>
        new(new(session, sourceId, error.LineNumber), Kind(error.Kind), error.FieldName);

    private static IssueKind Kind(W3cParseErrorKind kind) => kind switch
    {
        W3cParseErrorKind.MissingFieldsDirective => IssueKind.MissingFieldsDirective,
        W3cParseErrorKind.InvalidFieldsDirective => IssueKind.InvalidFieldsDirective,
        W3cParseErrorKind.FieldCountMismatch => IssueKind.FieldCountMismatch,
        W3cParseErrorKind.InvalidNumber => IssueKind.InvalidNumber,
        W3cParseErrorKind.InvalidDateTime => IssueKind.InvalidDateTime,
        W3cParseErrorKind.LineTooLong => IssueKind.LineTooLong,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
