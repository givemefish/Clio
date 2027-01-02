using System.Runtime.CompilerServices;
using Clio.Application;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>讓測試控制預覽與批次讀取的時間點。Clio.Desktop.Tests 也使用這份檔案。</summary>
internal sealed class GatedExport(IExportQueryService inner) : IExportQueryService
{
    /// <summary>取得預覽後、交給畫面前呼叫。刻意不理會取消權杖，模擬晚到的回應。</summary>
    public Func<ExportRequest, Task>? BeforeReply { get; set; }

    /// <summary>讀到一批後、交給寫入端前呼叫。</summary>
    public Func<CancellationToken, Task>? BeforeBatch { get; set; }

    public async Task<ExportPreview> GetPreviewAsync(ExportRequest request, int maxRows, CancellationToken cancellationToken)
    {
        if (BeforeReply is not { } wait)
        {
            return await inner.GetPreviewAsync(request, maxRows, cancellationToken);
        }

        var preview = await inner.GetPreviewAsync(request, maxRows, CancellationToken.None);
        await wait(request);
        return preview;
    }

    public async IAsyncEnumerable<IReadOnlyList<ExportRow>> ReadAsync(
        ExportRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var batch in inner.ReadAsync(request, cancellationToken))
        {
            if (BeforeBatch is { } wait)
            {
                await wait(cancellationToken);
            }

            yield return batch;
        }
    }
}

/// <summary>回傳固定的位置，並記錄建議的檔名。</summary>
internal sealed class FakeExportPicker : IExportPicker
{
    public ExportTarget? Next { get; set; }

    public List<string> Suggested { get; } = [];

    public Task<ExportTarget?> PickAsync(string suggestedName, ExportFormat format)
    {
        Suggested.Add(suggestedName);
        return Task.FromResult(Next);
    }
}
