namespace Clio.W3c;

/// <summary>
/// 一筆解析成功的請求。型別化屬性為 <see langword="null"/> 時，表示欄位未列出或值為 <c>-</c>，與數值 0 不同。
/// </summary>
public sealed class W3cLogEntry : W3cParseResult
{
    private readonly FieldMap _fields;
    private readonly string _line;
    private readonly Range[] _ranges;

    internal W3cLogEntry(string source, long lineNumber, FieldMap fields, string line, Range[] ranges)
        : base(source, lineNumber)
    {
        _fields = fields;
        _line = line;
        _ranges = ranges;
    }

    /// <summary>由 <c>date</c> 與 <c>time</c> 合成的 UTC 時間。</summary>
    public DateTimeOffset? Timestamp { get; internal init; }

    /// <summary><c>sc-status</c>。</summary>
    public int? Status { get; internal init; }

    /// <summary><c>sc-substatus</c>。</summary>
    public int? SubStatus { get; internal init; }

    /// <summary><c>sc-win32-status</c>。採 64 位元，因為 IIS 會寫出超過 <see cref="int.MaxValue"/> 的無號錯誤碼。</summary>
    public long? Win32Status { get; internal init; }

    /// <summary><c>sc-bytes</c>，伺服器送出的位元組數。</summary>
    public long? BytesSent { get; internal init; }

    /// <summary><c>cs-bytes</c>，伺服器收到的位元組數。</summary>
    public long? BytesReceived { get; internal init; }

    /// <summary><c>time-taken</c>，單位為毫秒，可能包含網路傳輸時間。</summary>
    public long? TimeTakenMilliseconds { get; internal init; }

    /// <summary>此列適用的欄名，依檔案中的順序排列。</summary>
    public IReadOnlyList<string> FieldNames => _fields.Names;

    /// <summary>
    /// 依欄名（不分大小寫）取得未解碼的原始值，<c>-</c> 也原樣傳回。欄位未列出時為 <see langword="null"/>。
    /// </summary>
    public string? GetRawValue(string fieldName)
    {
        var index = _fields.IndexOf(fieldName);
        return index < 0 ? null : _line[_ranges[index]];
    }

    /// <summary>依欄名取得未解碼的值。欄位未列出或值為 <c>-</c> 時為 <see langword="null"/>。</summary>
    public string? GetValue(string fieldName) => GetRawValue(fieldName) is { } value && value != "-" ? value : null;
}
