using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>
/// 一個工作階段的暫存目錄與資料庫。每項操作使用自己的連線，關閉時先取消並等待進行中的操作。
/// </summary>
internal sealed class StorageSession
{
    private const string MemoryLimit = "1GB";
    private const long DiskFullThreshold = 16 * 1024 * 1024;
    private const int DeleteAttempts = 5;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DuckDBConnection _keepOpen;
    private int _running;
    private Task? _closed;

    private StorageSession(SessionId id, string directory)
    {
        Id = id;
        Directory = directory;
        ConnectionString = new DuckDBConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "session.duckdb"),
            TempDirectory = Path.Combine(directory, "spill"),
            MemoryLimit = MemoryLimit,
            // 全程離線，不下載也不載入擴充套件，SQL 也不能存取其他檔案。
            AutoinstallKnownExtensions = false,
            AutoloadKnownExtensions = false,
            EnableExternalAccess = false,
        }.ConnectionString;
        _keepOpen = new DuckDBConnection(ConnectionString);
    }

    public SessionId Id { get; }

    public string Directory { get; }

    public string ConnectionString { get; }

    /// <summary>結束寫入後才有值，此後可以查詢。</summary>
    public SessionSummary? Summary { get; set; }

    public static StorageSession Create(string rootDirectory, CancellationToken cancellationToken)
    {
        var id = new SessionId(Guid.NewGuid());
        var directory = Path.Combine(rootDirectory, id.Value.ToString("N"));
        StorageSession? session = null;
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            session = new StorageSession(id, directory);
            session._keepOpen.Open();
            session._keepOpen.Execute(Sql.CreateSchema, cancellationToken);
            return session;
        }
        catch (Exception exception)
        {
            session?._keepOpen.Dispose();
            TryDelete(directory);
            throw Translate(exception, directory, cancellationToken);
        }
    }

    /// <summary>在背景以獨立連線執行。</summary>
    /// <exception cref="OperationCanceledException">呼叫端取消，或工作階段正在關閉。</exception>
    public async Task<T> RunAsync<T>(Func<DuckDBConnection, CancellationToken, T> operation, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_closed is not null)
            {
                throw new OperationCanceledException("工作階段已釋放。");
            }

            _running++;
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
            return await Task.Run(() =>
            {
                try
                {
                    using var connection = new DuckDBConnection(ConnectionString);
                    connection.Open();
                    return operation(connection, linked.Token);
                }
                catch (Exception exception) when (exception is not ArgumentException and not StorageException)
                {
                    throw Translate(exception, Directory, cancellationToken.IsCancellationRequested ? cancellationToken : linked.Token);
                }
            }, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _running--;
                if (_running == 0 && _closed is not null)
                {
                    _idle.TrySetResult();
                }
            }
        }
    }

    /// <summary>關閉資料庫並刪除暫存目錄。重複呼叫會等待同一次關閉。</summary>
    public Task CloseAsync()
    {
        lock (_gate)
        {
            if (_closed is null)
            {
                if (_running == 0)
                {
                    _idle.TrySetResult();
                }

                _closed = Task.Run(CloseCoreAsync);
            }

            return _closed;
        }
    }

    public static bool TryDelete(string directory)
    {
        try
        {
            if (System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.Delete(directory, recursive: true);
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task CloseCoreAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        await _idle.Task.ConfigureAwait(false);
        try
        {
            // 資料庫隨即刪除，關閉時不需把 WAL 併回主檔。匯入大量資料後取消可省下大部分等待。
            _keepOpen.Execute(Sql.SkipCheckpoint, CancellationToken.None);
        }
        catch (DuckDBException)
        {
            // 只影響關閉速度。
        }

        _keepOpen.Dispose();

        // 防毒軟體或索引服務可能短暫開啟剛建立的檔案。
        for (var attempt = 1; !TryDelete(Directory) && attempt < DeleteAttempts; attempt++)
        {
            await Task.Delay(DeleteRetryDelay).ConfigureAwait(false);
        }
    }

    private static Exception Translate(Exception exception, string directory, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new OperationCanceledException("操作已取消。", exception, cancellationToken);
        }

        // 系統的磁碟錯誤文字會隨 Windows 語言改變，因此改看剩餘空間。
        return IsDiskFull(directory)
            ? new StorageException(ImportFailureReason.DiskFull, "磁碟空間不足，無法寫入暫存。", exception)
            : new StorageException(ImportFailureReason.StorageFailure, "暫存資料庫無法完成操作。", exception);
    }

    private static bool IsDiskFull(string directory)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(directory)).AvailableFreeSpace < DiskFullThreshold;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
