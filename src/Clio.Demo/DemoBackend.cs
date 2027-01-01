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
    private readonly ConcurrentDictionary<SessionId, Session> _sessions = new();

    private sealed record Session(IReadOnlyList<RequestDetail> Requests, IReadOnlyList<IssueSummary> Issues);

    /// <summary>模擬已儲存的規則，只保留在記憶體，也不會套用到下一次匯入。</summary>
    public IReadOnlyList<FolderRule> SavedRules { get; private set; } = [];

    public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken)
    {
        var skipped = new List<SkippedSource>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DemoScenario? scenario = null;
        var demoFolder = false;
        var hasFolders = false;

        foreach (var path in request.Paths)
        {
            if (DemoPath.TryParse(path, out var chosen, out var folder))
            {
                scenario ??= chosen;
                demoFolder |= folder;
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
                hasFolders |= extension.Length == 0;
                scenario ??= DemoScenario.Samples;
            }
        }

        var sources = new List<LogSource>();
        if (scenario is { } found)
        {
            var files = DemoData.Files(found);
            for (var index = 0; index < files.Count; index++)
            {
                var file = files[index];
                if (demoFolder && !request.Recursive && file.Folder.Length > 0)
                {
                    continue;
                }

                var attribution = request.DetectHosts
                    ? file.Attribution
                    : file.Attribution with { Host = null, Evidence = HostEvidence.None, HasConflict = false };
                sources.Add(new(index + 1, index, file.Name, DemoData.FullPath(found, file), file.Path, attribution));
            }

            if (demoFolder)
            {
                skipped.Add(new("readme.txt", SkipReason.NotLogFile));
                skipped.Add(new("latest", SkipReason.DirectoryLink));
                if (!request.Recursive)
                {
                    skipped.AddRange(files.Select(f => f.Folder).Where(f => f.Length > 0).Distinct()
                        .Select(f => new SkippedSource(f, SkipReason.Subfolder)));
                }
            }
        }

        return Task.FromResult(new SourcePreparation(sources, skipped, hasFolders || demoFolder));
    }

    public async Task<ImportOutcome> ImportAsync(
        ImportRequest request, IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        var scenario = DemoScenario.Samples;
        var files = new List<(LogSource Source, DemoFile File)>();
        foreach (var source in request.Sources)
        {
            if (!DemoData.TryFind(source.FullPath, out var found))
            {
                return new ImportOutcome.Failed(ImportFailureReason.FileNotFound, source.DisplayName);
            }

            scenario = found.Scenario;
            files.Add((source, found.File));
        }

        long requests = 0;
        long issues = 0;
        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                var file = files[index].File;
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
            return await CancelAsync(scenario);
        }

        var id = new SessionId(Guid.NewGuid());
        var order = files.ToDictionary(f => f.Source.Id, f => f.Source.Order);
        var session = new Session(
            [.. files
                .SelectMany(f => f.File.Requests.Select(r => r with
                {
                    Summary = r.Summary with { Key = new(id, f.Source.Id, r.Summary.Key.LineNumber) },
                }))
                .OrderBy(r => r.Summary.TimeUtc ?? DateTimeOffset.MaxValue)
                .ThenBy(r => order[r.Summary.Key.SourceId])
                .ThenBy(r => r.Summary.Key.LineNumber)],
            [.. files
                .SelectMany(f => f.File.Issues.Select(i => i with { Key = new(id, f.Source.Id, i.Key.LineNumber) }))
                .OrderBy(i => order[i.Key.SourceId])
                .ThenBy(i => i.Key.LineNumber)]);

        // 最後一次進度回報之後、發布之前仍可取消。發布後才收到的取消不生效。
        if (cancellationToken.IsCancellationRequested)
        {
            return await CancelAsync(scenario);
        }

        _sessions[id] = session;
        if (request.RulesToSave.Count > 0)
        {
            SavedRules = request.RulesToSave;
        }

        return new ImportOutcome.Completed(new(id,
            [.. files.Select(f => new SourceSummary(
                f.Source.Id, f.Source.DisplayName, f.Source.Attribution, f.File.Requests.Count, f.File.Issues.Count))]));
    }

    private async Task<ImportOutcome> CancelAsync(DemoScenario scenario)
    {
        if (scenario == DemoScenario.Slow)
        {
            await _delay(SlowCleanup, CancellationToken.None);
        }

        return new ImportOutcome.Canceled();
    }

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken) =>
        PageOf(_sessions[query.Session].Requests.Select(r => r.Summary), r => r.Key, query, cancellationToken);

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken) =>
        PageOf(_sessions[query.Session].Issues, i => i.Key, query, cancellationToken);

    public Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_sessions.TryGetValue(key.Session, out var session)
            ? session.Requests.FirstOrDefault(r => r.Summary.Key == key)
            : null);
    }

    private static Task<Page<T>> PageOf<T>(
        IEnumerable<T> sorted, Func<T, EntryKey> key, PageQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var matches = sorted.Where(x => query.Sources.Contains(key(x).SourceId)).ToList();
        IReadOnlyList<T> items = [.. matches.Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)];
        return Task.FromResult(new Page<T>(items, query.PageNumber, matches.Count));
    }
}
