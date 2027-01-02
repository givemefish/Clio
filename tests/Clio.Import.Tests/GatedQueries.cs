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

/// <summary>取得資料後延後交給畫面。刻意不理會取消權杖，模擬晚到的回應。</summary>
internal sealed class GatedAnalysis(IAnalysisQueryService inner) : IAnalysisQueryService
{
    public Func<Task>? Before { get; set; }

    public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken) =>
        ReplyAsync(inner.GetSummaryAsync(criteria, CancellationToken.None), Before);

    public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken) =>
        ReplyAsync(inner.GetTrendAsync(query, CancellationToken.None), Before);

    public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken) => inner.GetGroupsAsync(query, cancellationToken);

    /// <summary>符合請求另外控制。</summary>
    public Func<Task>? BeforeMatches { get; set; }

    public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken) =>
        ReplyAsync(inner.GetMatchesAsync(query, CancellationToken.None), BeforeMatches);

    private static async Task<T> ReplyAsync<T>(Task<T> query, Func<Task>? wait)
    {
        var result = await query;
        if (wait is not null)
        {
            await wait();
        }

        return result;
    }
}
