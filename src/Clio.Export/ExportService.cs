using Clio.Application;

namespace Clio.Export;

/// <summary>串流寫出 CSV、JSON 與 XLSX。</summary>
public sealed class ExportService : IExportService
{
    private readonly IExportQueryService _queries;
    private readonly ExportFiles _files;

    public ExportService(IExportQueryService queries)
        : this(queries, new())
    {
    }

    internal ExportService(IExportQueryService queries, ExportFiles files) => (_queries, _files) = (queries, files);

    // 檔案與格式工作都在背景執行。不傳入權杖，讓開始前的取消同樣以結果回報。
    public Task<ExportOutcome> ExportAsync(
        ExportRequest request, ExportDestination destination, IProgress<ExportProgress> progress, CancellationToken cancellationToken) =>
        Task.Run(() => RunAsync(request, destination, progress, cancellationToken), CancellationToken.None);

    private async Task<ExportOutcome> RunAsync(
        ExportRequest request, ExportDestination destination, IProgress<ExportProgress> progress, CancellationToken cancellationToken)
    {
        string? temporary = null;
        ExportOutcome? outcome = null;
        try
        {
            outcome = await WriteAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            outcome = new ExportOutcome.Canceled();
        }
        catch (StorageException exception)
        {
            outcome = new ExportOutcome.Failed(
                exception.Reason == ImportFailureReason.DiskFull ? ExportFailureReason.DiskFull : ExportFailureReason.QueryFailure);
        }
        catch (CellTooLongException)
        {
            outcome = new ExportOutcome.Failed(ExportFailureReason.CellTooLong);
        }
        catch (Exception exception) when (ExportFiles.IsFileError(exception))
        {
            outcome = new ExportOutcome.Failed(ExportFiles.Reason(exception));
        }
        finally
        {
            // 未預期的例外同樣先清理再往外傳。
            if (temporary is not null && outcome is not ExportOutcome.Completed
                && !await _files.TryDeleteAsync(temporary).ConfigureAwait(false) && outcome is not null)
            {
                outcome = outcome with { LeftoverPath = temporary };
            }
        }

        return outcome;

        async Task<ExportOutcome> WriteAsync()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ExportFiles.Check(destination) is { } reason)
            {
                return new ExportOutcome.Failed(reason);
            }

            long total;
            IAsyncEnumerable<IReadOnlyList<ExportRow>> batches;
            try
            {
                total = (await _queries.GetPreviewAsync(request, 1, cancellationToken).ConfigureAwait(false)).MatchCount;
                batches = _queries.ReadAsync(request, cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // 工作階段已釋放。
                return new ExportOutcome.Canceled();
            }

            var path = ExportFiles.TemporaryPath(destination);
            var stream = _files.Create(path);
            temporary = path;
            var written = 0L;
            await using (stream.ConfigureAwait(false))
            {
                var writer = RowWriter.Create(stream, request);
                await writer.BeginAsync(cancellationToken).ConfigureAwait(false);
                progress.Report(new(0, total));
                await foreach (var batch in batches.ConfigureAwait(false))
                {
                    foreach (var row in batch)
                    {
                        await writer.WriteAsync(row, cancellationToken).ConfigureAwait(false);
                    }

                    written += batch.Count;
                    progress.Report(new(written, total));
                }

                await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
                (stream as FileStream)?.Flush(flushToDisk: true);
            }

            // 工作階段完成後不再改變，筆數不符代表讀取不完整。
            if (written != total)
            {
                return new ExportOutcome.Failed(ExportFailureReason.QueryFailure);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return _files.Replace(path, destination) is { } refused
                ? new ExportOutcome.Failed(refused)
                : new ExportOutcome.Completed(written);
        }
    }
}
