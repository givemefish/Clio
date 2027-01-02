using System.Diagnostics;
using Clio.Application;
using Clio.W3c;

namespace Clio.Import;

/// <summary>批次與進度設定。</summary>
public sealed record ImportOptions
{
    /// <summary>一批的請求與問題合計上限。</summary>
    public int BatchRows { get; init; } = 10_000;

    /// <summary>一批的估計大小上限。超過上限的單筆獨立成批。</summary>
    public long BatchBytes { get; init; } = 8 * 1024 * 1024;

    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(200);
}

/// <summary>串流解析來源檔案，套用遮罩後分批寫入新的工作階段，全部核對完成才發布。</summary>
public sealed class ImportService(ISessionStore store, ISourceRuleStore rules, ImportOptions? options = null, IDeviceDetector? devices = null)
    : IImportService
{
    private readonly ImportOptions _options = options ?? new();
    private readonly IDeviceDetector _devices = devices ?? new RuleDeviceDetector();
    private readonly W3cLogParser _parser = new();

    private sealed class SourceException(ImportFailureReason reason, string fileName) : Exception
    {
        public ImportFailureReason Reason => reason;

        public string FileName => fileName;
    }

    public Task<ImportOutcome> ImportAsync(
        ImportRequest request, IProgress<ImportProgress> progress, CancellationToken cancellationToken) =>
        Task.Run(() => RunAsync(request, progress, cancellationToken), CancellationToken.None);

    private async Task<ImportOutcome> RunAsync(
        ImportRequest request, IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        try
        {
            SessionSummary session;
            var attributions = new Dictionary<int, SourceAttribution>();
            var writer = await store.BeginAsync(request.Sources, cancellationToken).ConfigureAwait(false);
            await using (writer.ConfigureAwait(false))
            {
                await ReadAsync(request, writer, attributions, progress, cancellationToken).ConfigureAwait(false);
                session = (await writer.CompleteAsync(attributions, cancellationToken).ConfigureAwait(false)) with
                {
                    ProxySettings = request.ProxySettings,
                    DeviceRulesVersion = _devices.RulesVersion,
                };
            }

            // 發布前最後一次檢查。之後才收到的取消不生效。
            if (cancellationToken.IsCancellationRequested)
            {
                await store.ReleaseAsync(session.Id).ConfigureAwait(false);
                return new ImportOutcome.Canceled();
            }

            return new ImportOutcome.Completed(session)
            {
                ChangedSources = [.. request.Sources
                    .Where(s => IsChanged(s.Attribution, attributions[s.Id]))
                    .OrderBy(s => s.Order)
                    .Select(s => s.Id)],
                RulesNotSaved = !await TrySaveRulesAsync(request).ConfigureAwait(false),
            };
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return new ImportOutcome.Canceled();
        }
        catch (SourceException exception)
        {
            return new ImportOutcome.Failed(exception.Reason, exception.FileName);
        }
        catch (StorageException exception)
        {
            return new ImportOutcome.Failed(exception.Reason, null);
        }
        catch (Exception)
        {
            return new ImportOutcome.Failed(ImportFailureReason.Unknown, null);
        }
    }

    private async Task ReadAsync(
        ImportRequest request, ISessionWriter writer, Dictionary<int, SourceAttribution> attributions,
        IProgress<ImportProgress> progress, CancellationToken cancellationToken)
    {
        var batch = new BatchWriter(writer, _options, cancellationToken);
        await using var _ = batch.ConfigureAwait(false);
        long requests = 0;
        long issues = 0;
        var completed = 0;
        var name = "";
        var lastReport = 0L;

        foreach (var source in request.Sources.OrderBy(s => s.Order))
        {
            name = source.DisplayName;
            ReportIfDue();
            var seen = new SourceObserver(request.Rules);
            var mapper = new RowMapper(writer.Id, source.Id, request.ProxySettings, _devices);
            var results = _parser.ParseFileAsync(source.FullPath, cancellationToken).GetAsyncEnumerator(cancellationToken);
            await using (results.ConfigureAwait(false))
            {
                while (await MoveNextAsync(results, name).ConfigureAwait(false))
                {
                    if (results.Current is W3cLogEntry entry)
                    {
                        seen.Add(entry);
                        var (row, bytes) = mapper.Map(entry);
                        requests++;
                        await batch.AddAsync(row, bytes).ConfigureAwait(false);
                    }
                    else
                    {
                        issues++;
                        await batch.AddAsync(mapper.Map((W3cParseError)results.Current)).ConfigureAwait(false);
                    }

                    ReportIfDue();
                }
            }

            attributions[source.Id] = AttributionResolver.Confirm(source, seen, request.Rules);
            completed++;
        }

        await batch.FinishAsync().ConfigureAwait(false);
        Report();

        void ReportIfDue()
        {
            if (lastReport == 0 || Stopwatch.GetElapsedTime(lastReport) >= _options.ProgressInterval)
            {
                Report();
            }
        }

        void Report()
        {
            lastReport = Stopwatch.GetTimestamp();
            progress.Report(new(name, completed, request.Sources.Count, requests, issues));
        }
    }

    /// <summary>只把讀取來源時的錯誤歸給該檔案，與寫入錯誤分開。</summary>
    private static async ValueTask<bool> MoveNextAsync(IAsyncEnumerator<W3cParseResult> results, string name)
    {
        try
        {
            return await results.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (FileErrors.IsFileError(exception))
        {
            throw new SourceException(FileErrors.Failure(exception), name);
        }
    }

    private async Task<bool> TrySaveRulesAsync(ImportRequest request)
    {
        var additions = new SourceRules(request.RulesToSave, request.ServerIpRulesToSave);
        if (additions.IsEmpty)
        {
            return true;
        }

        try
        {
            await rules.SaveAsync(additions, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>只有主機依據改變而名稱相同時，來源樹的分組不變，不需提示。站台是否套用規則會顯示在畫面，改變時須提示。</summary>
    private static bool IsChanged(SourceAttribution before, SourceAttribution after) =>
        before.Host != after.Host || before.Site != after.Site
        || before.HasConflict != after.HasConflict || before.HasSiteConflict != after.HasSiteConflict
        || before.IsSiteFromRule != after.IsSiteFromRule;
}
