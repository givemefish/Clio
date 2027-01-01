using Clio.Application;

namespace Clio.Import.Tests;

/// <summary>在取得資料後延後交給畫面。刻意不理會取消權杖，模擬晚到的回應。Clio.Desktop.Tests 也使用這份檔案。</summary>
internal sealed class GatedQueries(ILogQueryService inner) : ILogQueryService
{
    public Func<EntryKey, Task>? BeforeDetail { get; set; }

    /// <summary>尚未回應的明細查詢。</summary>
    public int Pending { get; private set; }

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken) =>
        inner.GetRequestsAsync(query, cancellationToken);

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken) =>
        inner.GetIssuesAsync(query, cancellationToken);

    public async Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        if (BeforeDetail is not { } wait)
        {
            return await inner.GetRequestDetailAsync(key, cancellationToken);
        }

        Pending++;
        try
        {
            var detail = await inner.GetRequestDetailAsync(key, CancellationToken.None);
            await wait(key);
            return detail;
        }
        finally
        {
            Pending--;
        }
    }
}
