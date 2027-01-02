using System.Buffers;
using System.Globalization;
using Clio.Application;

namespace Clio.Export;

/// <summary>逐列輸出的文字格式。只寫入緩衝區，檔案由 <see cref="ExportService"/> 負責。</summary>
internal abstract class RowFormat
{
    public abstract void Begin(IBufferWriter<byte> output, IReadOnlyList<ExportColumn> columns);

    public abstract void Write(IBufferWriter<byte> output, ExportRow row);

    public abstract void End(IBufferWriter<byte> output);

    /// <summary>UTC ISO 8601，固定七位小數。</summary>
    protected static string Time(long utcTicks) =>
        new DateTime(utcTicks, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
