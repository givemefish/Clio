using System.Buffers;
using Clio.Application;

namespace Clio.Export;

/// <summary>
/// 把資料列寫入已開啟的檔案。只有 <see cref="CompleteAsync"/> 成功後內容才完整。
/// 取消或失敗時直接捨棄，不需釋放，檔案由 <see cref="ExportService"/> 關閉並刪除。
/// </summary>
internal abstract class RowWriter
{
    /// <summary>緩衝區達到此大小就寫入檔案。</summary>
    protected const int FlushThreshold = 64 * 1024;

    public abstract ValueTask BeginAsync(CancellationToken cancellationToken);

    public abstract ValueTask WriteAsync(ExportRow row, CancellationToken cancellationToken);

    public abstract ValueTask CompleteAsync(CancellationToken cancellationToken);

    public static RowWriter Create(Stream stream, ExportRequest request) => request.Format switch
    {
        ExportFormat.Csv => new TextRowWriter(stream, new CsvFormat(), request.Columns),
        ExportFormat.Json => new TextRowWriter(stream, new JsonFormat(), request.Columns),
        ExportFormat.Xlsx => new XlsxRowWriter(stream, request.Columns, request.Scope is ExportScope.RequestScope ? "requests" : "issues"),
        _ => throw new ArgumentOutOfRangeException(nameof(request)),
    };
}

/// <summary>逐列輸出的文字格式。</summary>
internal sealed class TextRowWriter(Stream stream, RowFormat format, IReadOnlyList<ExportColumn> columns) : RowWriter
{
    private readonly ArrayBufferWriter<byte> _buffer = new(2 * FlushThreshold);

    public override ValueTask BeginAsync(CancellationToken cancellationToken)
    {
        format.Begin(_buffer, columns);
        return default;
    }

    public override ValueTask WriteAsync(ExportRow row, CancellationToken cancellationToken)
    {
        format.Write(_buffer, row);
        return _buffer.WrittenCount >= FlushThreshold ? FlushAsync(cancellationToken) : default;
    }

    public override ValueTask CompleteAsync(CancellationToken cancellationToken)
    {
        format.End(_buffer);
        return FlushAsync(cancellationToken);
    }

    private async ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        await stream.WriteAsync(_buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
        _buffer.ResetWrittenCount();
    }
}
