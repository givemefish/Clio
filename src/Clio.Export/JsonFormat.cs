using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Clio.Application;

namespace Clio.Export;

/// <summary>UTF-8 陣列，每列一個物件並各占一行。沒有 BOM，缺值一律寫出 <c>null</c>。</summary>
internal sealed class JsonFormat : RowFormat, IDisposable
{
    // 保留中文等文字的可讀性，HTML 相關字元仍會跳脫。
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private JsonEncodedText[] _names = [];
    private Utf8JsonWriter? _writer;
    private bool _hasRows;

    public override void Begin(IBufferWriter<byte> output, IReadOnlyList<ExportColumn> columns)
    {
        _names = [.. columns.Select(c => JsonEncodedText.Encode(c.Name))];
        _writer = new(output, Options);
        output.Write("["u8);
    }

    public override void Write(IBufferWriter<byte> output, ExportRow row)
    {
        output.Write(_hasRows ? ",\n"u8 : "\n"u8);
        _hasRows = true;
        var writer = _writer!;
        writer.Reset(output);
        writer.WriteStartObject();
        for (var index = 0; index < _names.Length; index++)
        {
            var value = row.Values[index];
            writer.WritePropertyName(_names[index]);
            switch (value.Type)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case ExportValueType.Integer:
                    writer.WriteNumberValue(value.Integer!.Value);
                    break;
                case ExportValueType.Timestamp:
                    writer.WriteStringValue(Time(value.UtcTicks!.Value));
                    break;
                case ExportValueType.Text:
                    writer.WriteStringValue(value.Text);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(row));
            }
        }

        writer.WriteEndObject();
        writer.Flush();
    }

    public override void End(IBufferWriter<byte> output) => output.Write(_hasRows ? "\n]\n"u8 : "]\n"u8);

    public void Dispose() => _writer?.Dispose();
}
