using System.Collections.Concurrent;
using Clio.Application;

namespace Clio.Demo;

/// <summary>
/// 以固定的合成資料實作全部契約，不存取檔案系統。002C 接入真實服務後可移除整個專案。
/// </summary>
/// <param name="delay">等待方式。測試可傳入立即完成的版本。</param>
public sealed class DemoBackend(Func<TimeSpan, CancellationToken, Task>? delay = null)
    : ISourcePreparer, IImportService, ILogQueryService
{
    private static readonly TimeSpan NormalStep = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan SlowStep = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan SlowCleanup = TimeSpan.FromMilliseconds(1200);
    private const int StepsPerFile = 5;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly ConcurrentDictionary<SessionId, IReadOnlyList<DemoFile>> _sessions = new();

    public Task<SourcePreparation> PrepareAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var skipped = new List<SkippedSource>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DemoScenario? scenario = null;

        foreach (var path in paths)
        {
            if (DemoPath.TryParse(path, out var chosen, out var folder))
            {
                scenario ??= chosen;
                if (folder)
                {
                    skipped.Add(new("readme.txt", SkipReason.NotLogFile));
                    skipped.Add(new("archive", SkipReason.Subfolder));
                }

                continue;
            }

            // 拖入的真實路徑只看名稱，檔案與資料夾都以固定樣本代替。
            var name = path.TrimEnd('\\', '/');
            name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
            var extension = Path.GetExtension(name);
            if (!seen.Add(path))
            {
                skipped.Add(new(name, SkipReason.Duplicate));
            }
            else if (extension.Length > 0 && !extension.Equals(".log", StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add(new(name, SkipReason.NotLogFile));
            }
            else
            {
                scenario ??= DemoScenario.Samples;
            }
        }

        IReadOnlyList<LogSource> sources = scenario is { } found
            ? [.. DemoData.Files(found).Select((file, index) => new LogSource(index + 1, index, file.Name, DemoPath.Create(found)))]
            : [];
        return Task.FromResult(new SourcePreparation(sources, skipped));
    }

    public async Task<ImportOutcome> ImportAsync(
        IReadOnlyList<LogSource> sources, IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        if (sources.Count == 0 || !DemoPath.TryParse(sources[0].FullPath, out var scenario, out _))
        {
            return new ImportOutcome.Failed(ImportFailureReason.FileNotFound, null);
        }

        var files = DemoData.Files(scenario);
        long requests = 0;
        long issues = 0;
        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                var file = files[index];
                for (var step = 0; step < StepsPerFile; step++)
                {
                    progress.Report(new(file.Name, index, files.Count,
                        requests + file.Requests.Count * step / StepsPerFile,
                        issues + file.Issues.Count * step / StepsPerFile));
                    await _delay(scenario == DemoScenario.Slow ? SlowStep : NormalStep, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (scenario == DemoScenario.Failure && index == 1)
                {
                    return new ImportOutcome.Failed(ImportFailureReason.AccessDenied, file.Name);
                }

                requests += file.Requests.Count;
                issues += file.Issues.Count;
                progress.Report(new(file.Name, index + 1, files.Count, requests, issues));
            }
        }
        catch (OperationCanceledException)
        {
            if (scenario == DemoScenario.Slow)
            {
                await _delay(SlowCleanup, CancellationToken.None);
            }

            return new ImportOutcome.Canceled();
        }

        var id = new SessionId(Guid.NewGuid());
        _sessions[id] = [.. files.Select((file, index) => file with
        {
            Requests = [.. file.Requests.Select(r => r with
            {
                Summary = r.Summary with { Key = new(id, sources[index].Id, r.Summary.Key.LineNumber) },
            })],
            Issues = [.. file.Issues.Select(i => i with { Key = new(id, sources[index].Id, i.Key.LineNumber) })],
        })];
        return new ImportOutcome.Completed(new(id,
            [.. files.Select((file, index) => new SourceSummary(
                sources[index].Id, sources[index].DisplayName, file.Requests.Count, file.Issues.Count))]));
    }

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken) =>
        PageOf(_sessions[query.Session].SelectMany(f => f.Requests).Select(r => r.Summary), r => r.Key, query, cancellationToken);

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken) =>
        PageOf(_sessions[query.Session].SelectMany(f => f.Issues), i => i.Key, query, cancellationToken);

    public Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_sessions.TryGetValue(key.Session, out var files)
            ? files.SelectMany(f => f.Requests).FirstOrDefault(r => r.Summary.Key == key)
            : null);
    }

    private static Task<Page<T>> PageOf<T>(
        IEnumerable<T> all, Func<T, EntryKey> key, PageQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var matches = all.Where(x => query.SourceId is null || key(x).SourceId == query.SourceId).ToList();
        IReadOnlyList<T> items = [.. matches.Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)];
        return Task.FromResult(new Page<T>(items, query.PageNumber, matches.Count));
    }
}
