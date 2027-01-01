using Clio.Application;

namespace Clio.Import;

/// <summary>把檔案系統的例外歸類。例外訊息可能含路徑，不向外傳遞。</summary>
internal static class FileErrors
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    public static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    public static ImportFailureReason Failure(Exception exception) => exception switch
    {
        FileNotFoundException or DirectoryNotFoundException => ImportFailureReason.FileNotFound,
        UnauthorizedAccessException or System.Security.SecurityException => ImportFailureReason.AccessDenied,
        IOException { HResult: SharingViolation or LockViolation } => ImportFailureReason.FileInUse,
        _ => ImportFailureReason.ReadFailure,
    };

    public static SkipReason Skip(Exception exception) => Failure(exception) switch
    {
        ImportFailureReason.FileNotFound => SkipReason.NotFound,
        ImportFailureReason.AccessDenied => SkipReason.AccessDenied,
        ImportFailureReason.FileInUse => SkipReason.FileInUse,
        _ => SkipReason.Unreadable,
    };
}
