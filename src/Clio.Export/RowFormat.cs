using System.Buffers;
using Clio.Application;

namespace Clio.Export;

/// <summary>逐列輸出的文字格式。只寫入緩衝區，檔案由 <see cref="TextRowWriter"/> 負責。</summary>
internal abstract class RowFormat
{
    public abstract void Begin(IBufferWriter<byte> output, IReadOnlyList<ExportColumn> columns);

    public abstract void Write(IBufferWriter<byte> output, ExportRow row);

    public abstract void End(IBufferWriter<byte> output);
}
