using System.Buffers;
using System.Globalization;
using System.Text;
using Clio.Application;

namespace Clio.Export;

/// <summary>UTF-8 BOM、逗號與 CRLF。缺值為空欄，空字串為 <c>""</c>。</summary>
internal sealed class CsvFormat : RowFormat
{
    private static readonly SearchValues<char> NeedsQuotes = SearchValues.Create("\",\r\n");

    public override void Begin(IBufferWriter<byte> output, IReadOnlyList<ExportColumn> columns)
    {
        output.Write(Encoding.UTF8.Preamble);
        Encoding.UTF8.GetBytes(string.Join(',', columns.Select(c => c.Name)) + "\r\n", output);
    }

    public override void Write(IBufferWriter<byte> output, ExportRow row)
    {
        for (var index = 0; index < row.Values.Count; index++)
        {
            if (index > 0)
            {
                output.Write(","u8);
            }

            // 每次都編碼完整的字串，代理對不會分成兩段。
            Encoding.UTF8.GetBytes(Text(row.Values[index]), output);
        }

        // 只有一欄且為缺值時會成為空行，多數讀取程式會略過該行而少一筆。
        output.Write(row.Values is [{ IsMissing: true }] ? "\"\"\r\n"u8 : "\r\n"u8);
    }

    public override void End(IBufferWriter<byte> output)
    {
    }

    private static string Text(ExportValue value) => value.Type switch
    {
        null => "",
        ExportValueType.Integer => value.Integer!.Value.ToString(CultureInfo.InvariantCulture),
        ExportValueType.Timestamp => Time(value.UtcTicks!.Value),
        ExportValueType.Text => Escape(value.Text!),
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static string Escape(string text)
    {
        if (IsFormula(text))
        {
            text = "'" + text;
        }

        return text.Length == 0 || text.AsSpan().ContainsAny(NeedsQuotes)
            ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : text;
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
