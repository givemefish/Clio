using System.IO;
using Clio.Application;
using Clio.Storage;
using Clio.Storage.Tests;

namespace Clio.Presentation.Tests;

/// <summary>
/// 把 002B 的合成資料寫入真實的暫存 DuckDB，再經由正式契約查詢。Clio.Desktop.Tests 也使用這份檔案。
/// </summary>
internal sealed class StoredSamples(params SampleFile[] files) : ISourcePreparer, IImportService, ILogQueryService, IAsyncDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"clio-002d-{Guid.NewGuid():N}");
    private DuckDbSessionStore? _store;

    private DuckDbSessionStore Store => _store ??= new(_root);

    public int Imports { get; private set; }

    public List<PageQuery> RequestQueries { get; } = [];

    public List<PageQuery> IssueQueries { get; } = [];

    public List<EntryKey> DetailQueries { get; } = [];

    /// <summary>取得資料後、交給畫面前呼叫。可在此延後或擲出例外。刻意不理會取消權杖，模擬晚到的回應。</summary>
    public Func<PageQuery, Task>? BeforeReply { get; set; }

    public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new SourcePreparation([.. files.Select(f => f.Source)], [], false));

    public async Task<ImportOutcome> ImportAsync(
        ImportRequest request, IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        Imports++;
        await using var writer = await Store.BeginAsync(request.Sources, cancellationToken);
        foreach (var file in files)
        {
            await writer.WriteAsync(
                [.. file.Requests.Select(r => r with { Summary = r.Summary with { Key = r.Summary.Key with { Session = writer.Id } } })],
                [.. file.Issues.Select(i => i with { Key = i.Key with { Session = writer.Id } })],
                cancellationToken);
        }

        return new ImportOutcome.Completed(
            await writer.CompleteAsync(new Dictionary<int, SourceAttribution>(), cancellationToken));
    }

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken)
    {
        RequestQueries.Add(query);
        return ReplyAsync(Store.GetRequestsAsync, query, cancellationToken);
    }

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken)
    {
        IssueQueries.Add(query);
        return ReplyAsync(Store.GetIssuesAsync, query, cancellationToken);
    }

    public Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        DetailQueries.Add(key);
        return Store.GetRequestDetailAsync(key, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await Store.DisposeAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root);
        }
    }

    private async Task<T> ReplyAsync<T>(
        Func<PageQuery, CancellationToken, Task<T>> read, PageQuery query, CancellationToken cancellationToken)
    {
        if (BeforeReply is not { } wait)
        {
            return await read(query, cancellationToken);
        }

        var result = await read(query, CancellationToken.None);
        await wait(query);
        return result;
    }
}
