namespace Clio.W3c;

/// <summary>一個資料列的解析結果：<see cref="W3cLogEntry"/> 或 <see cref="W3cParseError"/>。</summary>
public abstract class W3cParseResult
{
    private protected W3cParseResult(string source, long lineNumber)
    {
        Source = source;
        LineNumber = lineNumber;
    }

    /// <summary>呼叫端提供的檔案識別。</summary>
    public string Source { get; }

    /// <summary>從 1 開始的實體行號，空行與註解也計入。</summary>
    public long LineNumber { get; }
}
