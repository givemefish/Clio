using Clio.Application;
using Clio.Demo;

namespace Clio.Presentation.Tests;

internal sealed class FakePicker : ISourcePicker
{
    public IReadOnlyList<string> Next { get; set; } = [];

    public TaskCompletionSource<IReadOnlyList<string>>? Pending { get; set; }

    public int Calls { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesAsync() => Pick();

    public Task<IReadOnlyList<string>> PickFolderAsync() => Pick();

    private Task<IReadOnlyList<string>> Pick()
    {
        Calls++;
        return Pending?.Task ?? Task.FromResult(Next);
    }
}

/// <summary>由測試決定何時結束，並記錄取消次數。</summary>
internal sealed class ManualImporter : IImportService
{
    private TaskCompletionSource<ImportOutcome> _pending = new();

    public int Calls { get; private set; }

    public int Cancellations { get; private set; }

    public ImportRequest Request { get; private set; } = new([], []);

    public IProgress<ImportProgress>? Progress { get; private set; }

    public Task<ImportOutcome> ImportAsync(
        ImportRequest request, IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        Calls++;
        Request = request;
        Progress = progress;
        _pending = new();
        cancellationToken.Register(() => Cancellations++);
        return _pending.Task;
    }

    public void Finish(ImportOutcome outcome) => _pending.SetResult(outcome);

    public void Throw(Exception exception) => _pending.SetException(exception);
}

/// <summary>每次查詢都停住，由測試決定完成順序。刻意不理會取消權杖，模擬晚到的回應。</summary>
internal sealed class ManualQueries : ILogQueryService
{
    public List<(PageQuery Query, TaskCompletionSource<Page<RequestSummary>> Result, CancellationToken Token)> Requests { get; } = [];

    public List<(PageQuery Query, TaskCompletionSource<Page<IssueSummary>> Result)> Issues { get; } = [];

    public List<(EntryKey Key, TaskCompletionSource<RequestDetail?> Result)> Details { get; } = [];

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken)
    {
        Requests.Add((query, new(), cancellationToken));
        return Requests[^1].Result.Task;
    }

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken)
    {
        Issues.Add((query, new()));
        return Issues[^1].Result.Task;
    }

    public Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        Details.Add((key, new()));
        return Details[^1].Result.Task;
    }
}

internal sealed class ImmediateContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => d(state);
}

internal static class Create
{
    public static readonly TimeZoneInfo Taipei = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

    public static DemoBackend InstantDemo() => new((_, _) => Task.CompletedTask);

    public static SourceSummary Source(
        int id, string name, long requests, long issues, string? environment = null, string? host = null, string? site = null) =>
        new(id, name, new(environment, host, site, HostEvidence.None), requests, issues);

    /// <summary>依顯示名稱尋找節點，路徑由根節點的下一層開始。</summary>
    public static SourceNode Node(this ExplorerViewModel explorer, params string[] path) =>
        path.Aggregate(explorer.Selection.Root, (node, name) => node.Children.Single(c => c.Name == name));

    /// <summary>只選取一個檔案。</summary>
    public static void SelectOnly(this ExplorerViewModel explorer, params SourceNode[] nodes)
    {
        explorer.Selection.ClearFilterCommand.Execute();
        explorer.Selection.Root.ToggleCommand.Execute();
        foreach (var node in nodes)
        {
            node.ToggleCommand.Execute();
        }
    }

    public static SourceNode File(this ExplorerViewModel explorer, string name) =>
        explorer.Node("未指定環境", "未指定主機", "未指定站台", name);

    public static RequestSummary Request(SessionId session, int source, long line, string path = "/") =>
        new(new(session, source, line), null, "GET", path, 200, 0);

    public static RequestDetail Detail(RequestSummary summary, params RawField[] fields) =>
        new(summary, null, null, null, null, null, fields);
}
