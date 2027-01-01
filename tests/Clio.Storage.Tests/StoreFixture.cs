using System.Globalization;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage.Tests;

/// <summary>每個測試各有自己的暫存根目錄。路徑含單引號、分號、空白與中文。</summary>
public abstract class StoreFixture : IAsyncLifetime
{
    protected static readonly IReadOnlyDictionary<int, SourceAttribution> NoChanges = new Dictionary<int, SourceAttribution>();

    private protected DuckDbSessionStore Store { get; private set; } = null!;

    protected string Root { get; } = Path.Combine(Path.GetTempPath(), $"clio 測試's;{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Store = new DuckDbSessionStore(Root);
        return Task.CompletedTask;
    }

    public virtual async Task DisposeAsync()
    {
        await Store.DisposeAsync();
        Assert.Empty(Store.UncleanedDirectories);
        if (Directory.Exists(Root))
        {
            Assert.Empty(Directory.GetFileSystemEntries(Root));
            Directory.Delete(Root);
        }
    }

    private protected async Task<SessionSummary> ImportAsync(SampleFile[] files, int batchSize = 1000)
    {
        await using var writer = await Store.BeginAsync([.. files.Select(f => f.Source)], default);
        foreach (var file in files)
        {
            foreach (var batch in file.Requests.Chunk(batchSize))
            {
                await writer.WriteAsync(Own(writer, batch), [], default);
            }

            await writer.WriteAsync([], Own(writer, file.Issues), default);
        }

        return await writer.CompleteAsync(NoChanges, default);
    }

    protected static RequestDetail[] Own(ISessionWriter writer, IEnumerable<RequestDetail> requests) =>
        [.. requests.Select(r => r with { Summary = r.Summary with { Key = r.Summary.Key with { Session = writer.Id } } })];

    protected static IssueSummary[] Own(ISessionWriter writer, IEnumerable<IssueSummary> issues) =>
        [.. issues.Select(i => i with { Key = i.Key with { Session = writer.Id } })];

    private protected Task<Page<RequestSummary>> RequestsAsync(SessionSummary session, SourceScope scope, int page = 1, int size = 200) =>
        Store.GetRequestsAsync(new(session.Id, scope, page, size), default);

    private protected Task<Page<IssueSummary>> IssuesAsync(SessionSummary session, SourceScope scope, int page = 1, int size = 200) =>
        Store.GetIssuesAsync(new(session.Id, scope, page, size), default);

    private protected async Task AssertCountsAsync(SessionSummary session, SourceScope scope, int requests, int issues)
    {
        var requestPage = await RequestsAsync(session, scope);
        var issuePage = await IssuesAsync(session, scope);
        Assert.Equal((requests, issues), ((int)requestPage.TotalCount, (int)issuePage.TotalCount));
        Assert.Equal((requests, issues), (requestPage.Items.Count, issuePage.Items.Count));
        Assert.All(requestPage.Items, r => Assert.True(scope.Contains(r.Key.SourceId)));
        Assert.All(issuePage.Items, i => Assert.True(scope.Contains(i.Key.SourceId)));
    }

    /// <summary>直接查詢工作階段的資料庫，不經過儲存層。</summary>
    private protected List<string> Raw(SessionId session, string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = new DuckDBConnection(Store.Find(session)!.ConnectionString);
        connection.Open();
        return connection.Query(sql, parameters,
            r => string.Join("|", Enumerable.Range(0, r.FieldCount)
                .Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture))), default);
    }
}

/// <summary>依賴 Windows 檔案鎖定語意的測試。</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "需要 Windows 的檔案鎖定。";
        }
    }
}
