namespace Clio.W3c;

/// <summary>資料列無法解析的原因。</summary>
public enum W3cParseErrorKind
{
    /// <summary>資料列之前沒有有效的 <c>#Fields:</c>。</summary>
    MissingFieldsDirective,

    /// <summary><c>#Fields:</c> 沒有欄名或欄名重複。</summary>
    InvalidFieldsDirective,

    /// <summary>欄位數與目前的欄位定義不符。</summary>
    FieldCountMismatch,

    /// <summary>數值欄位不是有效的非負整數，或超出範圍。</summary>
    InvalidNumber,

    /// <summary>日期與時間無法合成 UTC 時間。</summary>
    InvalidDateTime,

    /// <summary>單行長度超過上限。</summary>
    LineTooLong,
}

/// <summary>已略過的一行。內容只含位置與原因，不含原始資料。</summary>
public sealed class W3cParseError : W3cParseResult
{
    internal W3cParseError(string source, long lineNumber, W3cParseErrorKind kind, string message, string? fieldName = null)
        : base(source, lineNumber)
    {
        Kind = kind;
        Message = message;
        FieldName = fieldName;
    }

    /// <summary>錯誤類別。</summary>
    public W3cParseErrorKind Kind { get; }

    /// <summary>可直接顯示的原因，不含原始欄位值。</summary>
    public string Message { get; }

    /// <summary>格式錯誤的欄名。與單一欄位無關的錯誤為 <see langword="null"/>。</summary>
    public string? FieldName { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Source}:{LineNumber} {Message}";
}
