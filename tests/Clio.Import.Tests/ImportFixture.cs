using System.Collections.Concurrent;
using Clio.Application;
using Clio.Presentation;
using Clio.Storage;

namespace Clio.Import.Tests;

/// <summary>每個測試各有自己的來源資料夾、暫存與規則檔，全部使用合成資料。</summary>
public abstract class ImportFixture : IAsyncLifetime
{
    /// <summary>docs/tasks/001-w3c-parser.md 的 A.log。</summary>
    protected const string A = """
        #Version: 1.0
        #Fields: date time cs-uri-stem sc-status time-taken sc-bytes
        2026-08-01 14:00:00 /orders 200 0 4294967296
        #Fields: sc-status cs-uri-stem time-taken x-trace
        503 /orders - t-7
        500 /broken
        200 /health 8 t-9
        """;

    /// <summary>docs/tasks/001-w3c-parser.md 的 B.log。</summary>
    protected const string B = """
        404 /orphan 1 t-0
        #Fields: cs-uri-stem sc-status time-taken
        /cart 500 bad
        /cart 500 12
        """;

    protected string Root { get; } = Path.Combine(Path.GetTempPath(), $"clio 匯入's {Guid.NewGuid():N}");

    protected string Logs => Path.Combine(Root, "logs");

    protected string Sessions => Path.Combine(Root, "sessions");

    protected string RulesPath => Path.Combine(Root, "settings", "rules.json");

    private protected DuckDbSessionStore Store { get; private set; } = null!;

    private protected HookedStore Hooked { get; private set; } = null!;

    private protected JsonSourceRuleStore Rules { get; private set; } = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Logs);
        Store = new(Sessions);
        Hooked = new(Store);
        Rules = new(RulesPath);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await Store.DisposeAsync();
        Assert.Empty(Store.UncleanedDirectories);
        Directory.Delete(Root, recursive: true);
    }

    protected string Write(string relative, string content)
    {
        var path = Path.Combine([Logs, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    protected string[] WriteSamples() => [Write("A.log", A), Write("B.log", B)];

    /// <summary>欄位行加上數筆資料。</summary>
    protected static string Log(string fields, params IEnumerable<string> rows) => $"#Fields: {fields}\n{string.Join('\n', rows)}\n";

    private protected SourcePreparer Preparer() => new(Rules);

    private protected ImportService Importer(ImportOptions? options = null) => new(Hooked, Rules, options);

    protected Task<SourcePreparation> PrepareAsync(params string[] paths) => Preparer().PrepareAsync(new(paths), default);

    protected static ImportRequest Request(SourcePreparation preparation) => new(preparation.Sources, []) { Rules = preparation.Rules };

    private protected async Task<ImportOutcome.Completed> ImportAsync(ImportRequest request, ImportOptions? options = null) =>
        Assert.IsType<ImportOutcome.Completed>(await Importer(options).ImportAsync(request, new NoProgress(), default));

    private protected async Task<SessionSummary> ImportAsync(params string[] paths) =>
        (await ImportAsync(Request(await PrepareAsync(paths)))).Session;

    protected static (long Requests, long Issues) Counts(SessionSummary session) =>
        (session.Sources.Sum(s => s.RequestCount), session.Sources.Sum(s => s.IssueCount));

    private protected async Task<List<RequestDetail>> DetailsAsync(SessionSummary session)
    {
        var page = await Store.GetRequestsAsync(new(session.Id, SourceScope.All, 1, 1000), default);
        var details = new List<RequestDetail>();
        foreach (var item in page.Items)
        {
            details.Add((await Store.GetRequestDetailAsync(item.Key, default))!);
        }

        return details;
    }

    /// <summary>上次結果仍可查詢，且只剩它的暫存。</summary>
    private protected async Task AssertOnlyAsync(SessionSummary session, int requests, int issues)
    {
        Assert.Equal(requests, (await Store.GetRequestsAsync(new(session.Id, SourceScope.All, 1, 200), default)).Items.Count);
        Assert.Equal(issues, (await Store.GetIssuesAsync(new(session.Id, SourceScope.All, 1, 200), default)).Items.Count);
        Assert.Equal(session.Id.Value.ToString("N"), Path.GetFileName(Assert.Single(Directory.GetDirectories(Sessions))));
    }

    /// <summary>來源檔沒有遺留的控制代碼。Windows 會拒絕移動仍開啟的檔案。</summary>
    protected static void AssertReleased(params IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }

            if (OperatingSystem.IsLinux())
            {
                Assert.DoesNotContain(path, Directory.GetFiles("/proc/self/fd").Select(TargetOf));
            }
        }

        static string? TargetOf(string descriptor)
        {
            try
            {
                return File.ResolveLinkTarget(descriptor, returnFinalTarget: false)?.FullName;
            }
            catch (IOException)
            {
                // 列舉後已關閉。
                return null;
            }
        }
    }
}

internal sealed class NoProgress : IProgress<ImportProgress>
{
    public void Report(ImportProgress value)
    {
    }
}

internal sealed class ActionProgress(Action<ImportProgress> handler) : IProgress<ImportProgress>
{
    public void Report(ImportProgress value) => handler(value);
}

/// <summary>包裝真實儲存層，讓測試在固定時間點介入並記錄每一批。</summary>
internal sealed class HookedStore(ISessionStore inner) : ISessionStore
{
    /// <summary>每批的筆數。</summary>
    public ConcurrentQueue<int> Batches { get; } = new();

    public ConcurrentQueue<RequestDetail> Rows { get; } = new();

    public ConcurrentQueue<IssueSummary> Issues { get; } = new();

    /// <summary>寫入前呼叫，參數為從 1 開始的批號。</summary>
    public Func<int, Task>? BeforeWrite { get; set; }

    /// <summary>寫入後呼叫。</summary>
    public Action<int>? AfterWrite { get; set; }

    public Action? BeforeComplete { get; set; }

    public Action? AfterComplete { get; set; }

    public IReadOnlyList<string> UncleanedDirectories => inner.UncleanedDirectories;

    public async Task<ISessionWriter> BeginAsync(IReadOnlyList<LogSource> sources, CancellationToken cancellationToken) =>
        new Writer(this, await inner.BeginAsync(sources, cancellationToken));

    public Task ReleaseAsync(SessionId session) => inner.ReleaseAsync(session);

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    private sealed class Writer(HookedStore store, ISessionWriter inner) : ISessionWriter
    {
        private int _batch;

        public SessionId Id => inner.Id;

        public async Task WriteAsync(
            IReadOnlyList<RequestDetail> requests, IReadOnlyList<IssueSummary> issues, CancellationToken cancellationToken)
        {
            var number = ++_batch;
            if (store.BeforeWrite is { } before)
            {
                await before(number);
            }

            await inner.WriteAsync(requests, issues, cancellationToken);
            store.Batches.Enqueue(requests.Count + issues.Count);
            foreach (var request in requests)
            {
                store.Rows.Enqueue(request);
            }

            foreach (var issue in issues)
            {
                store.Issues.Enqueue(issue);
            }

            store.AfterWrite?.Invoke(number);
        }

        public async Task<SessionSummary> CompleteAsync(
            IReadOnlyDictionary<int, SourceAttribution> finalAttributions, CancellationToken cancellationToken)
        {
            store.BeforeComplete?.Invoke();
            var summary = await inner.CompleteAsync(finalAttributions, cancellationToken);
            store.AfterComplete?.Invoke();
            return summary;
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}

internal sealed class FakePicker : ISourcePicker
{
    public IReadOnlyList<string> Next { get; set; } = [];

    public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(Next);

    public Task<IReadOnlyList<string>> PickFolderAsync() => Task.FromResult(Next);
}

/// <summary>以單一執行緒代替 UI 執行緒，讓 ViewModel 的接續工作依序執行。</summary>
internal static class UiThread
{
    public static async Task Run(Func<Task> test)
    {
        using var queue = new BlockingCollection<(SendOrPostCallback Callback, object? State)>();
        var thread = Task.Factory.StartNew(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new Context(queue));
            var task = test();
            task.ContinueWith(_ => queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in queue.GetConsumingEnumerable())
            {
                callback(state);
            }

            return task;
        }, TaskCreationOptions.LongRunning);
        await (await thread);
    }

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 3000, "等待逾時。");
            await Task.Delay(10);
        }
    }

    private sealed class Context(BlockingCollection<(SendOrPostCallback, object?)> queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // 測試已結束。
            }
        }
    }
}
