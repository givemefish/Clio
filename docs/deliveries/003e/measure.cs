// 003E 的操作耗時量測，不屬於自動測試。執行：dotnet run -c Release docs/deliveries/003e/measure.cs -- [筆數] [匯入次數]
// 從合成檔匯入，經由 ViewModel 操作，量到畫面資料就緒為止，不含 WPF 繪圖。
#:project ../../../src/Clio.Import/Clio.Import.csproj
#:project ../../../src/Clio.Presentation/Clio.Presentation.csproj
#:project ../../../src/Clio.Storage/Clio.Storage.csproj
#:property PublishAot=false

using System.Collections.Concurrent;
using System.Diagnostics;
using Clio.Application;
using Clio.Import;
using Clio.Presentation;
using Clio.Storage;

const int SourceCount = 8;
const int UrlCount = 20_000;
const int Warm = 10;
var total = args.Length > 0 ? int.Parse(args[0]) : 1_000_000;
var imports = args.Length > 1 ? int.Parse(args[1]) : 3;
var root = Path.Combine(Path.GetTempPath(), $"clio-measure-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
var paths = WriteLogs();
var times = new Dictionary<string, (List<double> Cold, List<double> Warm)>();

var queue = new BlockingCollection<(SendOrPostCallback, object?)>();
SynchronizationContext.SetSynchronizationContext(new QueueContext(queue));
var run = RunAsync();
_ = run.ContinueWith(_ => queue.CompleteAdding(), TaskScheduler.Default);
foreach (var (callback, state) in queue.GetConsumingEnumerable())
{
    callback(state);
}

await run;
Directory.Delete(root, recursive: true);

async Task RunAsync()
{
    for (var n = 0; n < imports; n++)
    {
        var rules = new JsonSourceRuleStore(Path.Combine(root, "rules.json"));
        var store = new DuckDbSessionStore(Path.Combine(root, "sessions"));
        var analysis = new Tracked(store);
        var shell = new ShellViewModel(new Picker(paths), new SourcePreparer(rules), new ImportService(store, rules), store, TimeZoneInfo.Utc, store, rules, analysis);
        shell.OpenFilesCommand.Execute();
        await Until(() => shell.Phase == ShellPhase.Prepared);
        foreach (var (row, i) in shell.Preparation!.Rows.Select((r, i) => (r, i)))
        {
            (row.Environment, row.Host, row.Site) = ("P", $"WEB{i % 4}", $"S{i}");
        }

        var watch = Stopwatch.StartNew();
        shell.StartImportCommand.Execute();
        await Until(() => shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
        Console.WriteLine($"第 {n + 1} 次匯入：{shell.Explorer!.RequestCount:N0} 筆，{watch.Elapsed.TotalSeconds:F1} 秒");
        var (explorer, page) = (shell.Explorer, shell.Explorer.Analysis!);

        for (var i = 0; i <= Warm; i++)
        {
            // 首次開啟分析頁，其後以移除 URL 條件重查同一組資料。
            if (i > 0)
            {
                page.UriText = "/none";
                page.ApplyCommand.Execute();
                await Ready(page);
            }

            watch.Restart();
            if (i == 0)
            {
                explorer.Tab = ExplorerTab.Analysis;
            }
            else
            {
                page.RemoveUriCommand.Execute();
            }

            await Until(() => page.Trend.IsReady);
            Record("趨勢圖可用", i, watch);
            await Ready(page);
            Record("趨勢圖、摘要與主機分組都完成", i, watch);
        }

        for (var i = 0; i <= Warm; i++)
        {
            page.Groups.IsByHost = true;
            await Ready(page);
            watch.Restart();
            page.Groups.IsByUri = true;
            await Ready(page);
            Record("改依 URL 分組", i, watch);
        }

        page.EditPeriodCommand.Execute();
        (page.StartText, page.EndText) = ("2026-08-01 10:00:00", "2026-08-01 11:00:00");
        page.ApplyPeriodCommand.Execute();
        await Ready(page);
        page.ViewMatchesCommand.Execute();
        await Until(() => !explorer.IsLoading);
        for (var i = 0; i <= Warm; i++)
        {
            watch.Restart();
            page.OnlyServerErrorsCommand.Execute();
            await Until(() => !explorer.IsLoading);
            Record($"1 小時內套用 5xx 到請求首頁（{explorer.RequestCount:N0} 筆符合）", i, watch);
            page.RemoveStatusCommand.Execute();
            await Until(() => !explorer.IsLoading);
        }

        explorer.ReturnToAnalysisCommand.Execute();
        await Ready(page);
        for (var i = 0; i <= Warm; i++)
        {
            page.ClearConditionsCommand.Execute();
            page.UriText = $"/item/{i}";
            page.ApplyCommand.Execute();
            await Ready(page);
            page.ClearConditionsCommand.Execute();
            await Task.Delay(10);
            var active = analysis.Running;
            watch.Restart();
            page.CancelQueryCommand.Execute();
            await Until(() => analysis.Running == 0);
            if (active > 0)
            {
                Record("取消到資料庫查詢全部結束", i, watch);
            }

            page.RetryCommand.Execute();
            await Ready(page);
        }

        await shell.ShutDownAsync();
    }

    foreach (var (name, (cold, warm)) in times)
    {
        Console.WriteLine($"{name}：首次 {(cold.Count == 0 ? "—" : string.Join("、", cold.Select(t => $"{t:F0}")))} ms，其後 {warm.Count} 次中位數 {Median(warm):F0} ms，最大 {warm.Max():F0} ms");
    }
}

void Record(string name, int round, Stopwatch watch)
{
    var elapsed = watch.Elapsed.TotalMilliseconds;
    if (!times.TryGetValue(name, out var lists))
    {
        times[name] = lists = ([], []);
    }

    (round == 0 ? lists.Cold : lists.Warm).Add(elapsed);
}

static double Median(List<double> values)
{
    var sorted = values.Order().ToList();
    return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
}

static Task Ready(AnalysisViewModel page) => Until(() => page is { Trend.IsReady: true, Summary.IsReady: true, Groups.Panel.IsReady: true });

static async Task Until(Func<bool> condition)
{
    var limit = Stopwatch.StartNew();
    while (!condition())
    {
        if (limit.Elapsed > TimeSpan.FromMinutes(2))
        {
            throw new TimeoutException();
        }

        // 讓出給佇列中的回應，不使用計時器，避免計入計時器的解析度。
        await Task.Yield();
    }
}

IReadOnlyList<string> WriteLogs()
{
    // 分布與 003B 相同：24 小時，約 2% 為 5xx、1% 缺時、1% 缺狀態、5% 缺耗時。前 1% 的 URL 占約 10% 的請求。
    var random = new Random(3);
    var start = new DateTime(2026, 8, 1);
    var files = Enumerable.Range(0, SourceCount).Select(i => Path.Combine(root, $"{i}.log")).ToList();
    var writers = files.Select(f => new StreamWriter(f)).ToList();
    foreach (var writer in writers)
    {
        writer.WriteLine("#Fields: date time cs-method cs-uri-stem sc-status time-taken sc-bytes cs-bytes");
    }

    for (var n = 0; n < total; n++)
    {
        var url = random.Next(10) == 0 ? random.Next(UrlCount / 100) : random.Next(UrlCount);
        var chance = random.Next(100);
        var status = chance < 2 ? $"{500 + random.Next(4)}" : chance < 3 ? "-" : chance < 10 ? "404" : "200";
        var time = random.Next(100) == 0 ? "- -" : $"{start.AddSeconds(random.Next(86_400)):yyyy-MM-dd HH:mm:ss}";
        var taken = random.Next(20) == 0 ? "-" : $"{random.Next(5_000)}";
        writers[n % SourceCount].WriteLine($"{time} GET /item/{url} {status} {taken} {random.Next(100_000)} {random.Next(2_000)}");
    }

    writers.ForEach(w => w.Dispose());
    Console.WriteLine($"{total:N0} 筆，{SourceCount} 個來源，{UrlCount:N0} 條 URL，檔案共 {files.Sum(f => new FileInfo(f).Length) / 1048576.0:F0} MiB，"
        + $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}，{Environment.ProcessorCount} 個邏輯處理器");
    return files;
}

sealed class Picker(IReadOnlyList<string> paths) : ISourcePicker
{
    public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(paths);

    public Task<IReadOnlyList<string>> PickFolderAsync() => Task.FromResult(paths);
}

sealed class QueueContext(BlockingCollection<(SendOrPostCallback, object?)> queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state)
    {
        if (!queue.IsAddingCompleted)
        {
            queue.Add((d, state));
        }
    }
}

/// <summary>計算尚未結束的統計查詢。</summary>
sealed class Tracked(IAnalysisQueryService inner) : IAnalysisQueryService
{
    private int _running;

    public int Running => Volatile.Read(ref _running);

    public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken token) => Track(inner.GetSummaryAsync(criteria, token));

    public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken token) => Track(inner.GetTrendAsync(query, token));

    public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken token) => Track(inner.GetGroupsAsync(query, token));

    public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken token) => Track(inner.GetMatchesAsync(query, token));

    private async Task<T> Track<T>(Task<T> query)
    {
        Interlocked.Increment(ref _running);
        try
        {
            return await query.ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }
}
