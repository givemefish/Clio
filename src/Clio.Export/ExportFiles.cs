using Clio.Application;

namespace Clio.Export;

/// <summary>目的檔與暫存檔的檔案操作。測試可覆寫以模擬磁碟錯誤。</summary>
internal class ExportFiles
{
    private const int DeleteAttempts = 5;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>核對目的檔能否寫入，不改動任何檔案。可以寫入時傳回 <see langword="null"/>。</summary>
    public static ExportFailureReason? Check(ExportDestination destination)
    {
        var path = destination.FullPath;
        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            return ExportFailureReason.DirectoryNotFound;
        }

        var identities = FileIdentity.OfPathAndParents(path);
        if (destination.ProtectedPaths.Any(p => FileIdentity.Of(p) is { } identity && identities.Contains(identity)))
        {
            return ExportFailureReason.DestinationProtected;
        }

        if (Directory.Exists(path))
        {
            return ExportFailureReason.AccessDenied;
        }

        if (!File.Exists(path))
        {
            return null;
        }

        return destination.CanOverwrite ? Probe(path) : ExportFailureReason.DestinationExists;
    }

    public static string TemporaryPath(ExportDestination destination) =>
        Path.Combine(Path.GetDirectoryName(destination.FullPath)!, $"clio-{Guid.NewGuid():N}.tmp");

    /// <summary>不使用 <see cref="FileStream"/> 的緩衝，寫入失敗後關閉檔案時不會再次寫入。</summary>
    public virtual Stream Create(string path) => new FileStream(path, new FileStreamOptions
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.None,
        Options = FileOptions.Asynchronous,
        BufferSize = 0,
    });

    /// <summary>同目錄更名，目的檔只會是原內容或完整的新內容。</summary>
    public virtual ExportFailureReason? Replace(string temporary, ExportDestination destination)
    {
        // 匯出可能持續數分鐘，期間目的檔或連結可能改變。
        if (Check(destination) is { } changed)
        {
            return changed;
        }

        try
        {
            File.Move(temporary, destination.FullPath, destination.CanOverwrite);
            return null;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            // Windows 對使用中的目的檔回報拒絕存取，重新核對才能分辨原因。
            return Check(destination) ?? Reason(exception);
        }
    }

    public virtual void Delete(string path) => File.Delete(path);

    /// <summary>防毒軟體可能短暫開啟剛寫入的檔案，因此重試。</summary>
    public async Task<bool> TryDeleteAsync(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Delete(path);
                return true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                if (attempt == DeleteAttempts)
                {
                    return false;
                }
            }

            await Task.Delay(DeleteRetryDelay).ConfigureAwait(false);
        }
    }

    public static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    /// <summary>只依例外的類別與代碼歸類。例外訊息可能含路徑，不向外傳遞。</summary>
    public static ExportFailureReason Reason(Exception exception) => exception switch
    {
        DirectoryNotFoundException => ExportFailureReason.DirectoryNotFound,
        UnauthorizedAccessException or System.Security.SecurityException => ExportFailureReason.AccessDenied,
        // ERROR_SHARING_VIOLATION、ERROR_LOCK_VIOLATION。
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => ExportFailureReason.DestinationInUse,
        // ERROR_DISK_FULL、ERROR_HANDLE_DISK_FULL，以及其他系統的 ENOSPC。
        IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 } => ExportFailureReason.DiskFull,
        _ => ExportFailureReason.WriteFailure,
    };

    /// <summary>要求獨占寫入權限後立即關閉，不改變內容。</summary>
    private static ExportFailureReason? Probe(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, bufferSize: 0);
            return null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return Reason(exception);
        }
    }
}
