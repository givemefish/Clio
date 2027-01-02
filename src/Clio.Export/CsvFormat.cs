using System.Buffers;
using System.Globalization;
using System.Text;
using Clio.Application;

namespace Clio.Export;

/// <summary>UTF-8 BOM、逗號與 CRLF。缺值為空欄，空字串為 <c>""</c>。</summary>
internal sealed class CsvFormat : RowFormat
{
    private static readonly SearchValues<char> NeedsQuotes = SearchValues.Create("\",\r\n");

    private readonly StringBuilder _line = new();

    public override void Begin(IBufferWriter<byte> output, IReadOnlyList<ExportColumn> columns)
    {
        output.Write(Encoding.UTF8.Preamble);
        Encoding.UTF8.GetBytes(string.Join(',', columns.Select(c => c.Name)) + "\r\n", output);
    }

    public override void Write(IBufferWriter<byte> output, ExportRow row)
    {
        _line.Clear();
        for (var index = 0; index < row.Values.Count; index++)
        {
            if (index > 0)
            {
                _line.Append(',');
            }

            Append(row.Values[index]);
        }

        // 只有一欄且為缺值時會成為空行，多數讀取程式會略過該行而少一筆。
        if (_line.Length == 0)
        {
            _line.Append("\"\"");
        }

        _line.Append("\r\n");
        foreach (var chunk in _line.GetChunks())
        {
            Encoding.UTF8.GetBytes(chunk.Span, output);
        }
    }

    public override void End(IBufferWriter<byte> output)
    {
    }

    private void Append(ExportValue value)
    {
        switch (value.Type)
        {
            case null:
                break;
            case ExportValueType.Integer:
                _line.Append(CultureInfo.InvariantCulture, $"{value.Integer}");
                break;
            case ExportValueType.Timestamp:
                _line.Append(Time(value.UtcTicks!.Value));
                break;
            case ExportValueType.Text:
                var text = value.Text!;
                if (IsFormula(text))
                {
                    text = "'" + text;
                }

                if (text.Length == 0 || text.AsSpan().ContainsAny(NeedsQuotes))
                {
                    text = $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
                }

                _line.Append(text);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    /// <summary>
    /// 試算表可能解讀為公式的文字。前置的空白、控制與不可見字元不影響判斷，
    /// 全形符號在東亞語系的試算表中同樣可以開始公式。
    /// </summary>
    internal static bool IsFormula(string text)
    {
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character)
                || char.GetUnicodeCategory(character) is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                continue;
            }

            return character is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠';
        }

        return false;
    }
}
