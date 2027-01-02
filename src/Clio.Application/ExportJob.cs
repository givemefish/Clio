using System.Diagnostics.CodeAnalysis;

namespace Clio.Application;

/// <summary>拒絕目的檔的原因。</summary>
public enum ExportDestinationError
{
    /// <summary>不是完整路徑，或沒有有效的檔名。</summary>
    InvalidPath,

    /// <summary>目的檔是輸入 Log，或位於工作階段暫存目錄。</summary>
    Protected,
}

/// <summary>
/// 使用者選擇的目的檔。建立時只比對路徑文字，不接觸檔案系統。
/// 連結與別名由 <see cref="IExportService"/> 在寫入前以實際檔案再次核對。
/// </summary>
public sealed class ExportDestination
{
    private ExportDestination(string fullPath, bool canOverwrite, IReadOnlyList<string> protectedPaths) =>
        (FullPath, CanOverwrite, ProtectedPaths) = (fullPath, canOverwrite, protectedPaths);

    public string FullPath { get; }

    /// <summary>使用者已明確同意取代既有檔案。未同意而檔案存在時，匯出失敗且不改動該檔。</summary>
    public bool CanOverwrite { get; }

    /// <summary>不可覆寫的完整路徑，無法改寫。</summary>
    public IReadOnlyList<string> ProtectedPaths { get; }

    /// <param name="path">目的檔的完整路徑。</param>
    /// <param name="canOverwrite">使用者是否已確認覆寫。</param>
    /// <param name="protectedPaths">輸入 Log 與工作階段暫存目錄。目錄會保護其下所有檔案。</param>
    /// <param name="destination">已驗證的目的檔。</param>
    /// <param name="error">拒絕原因。</param>
    public static bool TryCreate(
        string path, bool canOverwrite, IEnumerable<string> protectedPaths,
        [NotNullWhen(true)] out ExportDestination? destination, [NotNullWhen(false)] out ExportDestinationError? error)
    {
        (destination, error) = (null, null);
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0') || !Path.IsPathFullyQualified(path))
        {
            error = ExportDestinationError.InvalidPath;
            return false;
        }

        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(full);
        // Windows 的無效字元包含冒號，一併排除寫入輸入檔替代資料流的路徑。
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = ExportDestinationError.InvalidPath;
            return false;
        }

        string[] locked = [.. protectedPaths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))];
        if (locked.Any(p => Covers(p, full)))
        {
            error = ExportDestinationError.Protected;
            return false;
        }

        destination = new(full, canOverwrite, Array.AsReadOnly(locked));
        return true;
    }

    private static bool Covers(string locked, string path) =>
        path.StartsWith(locked, StringComparison.OrdinalIgnoreCase)
        && (path.Length == locked.Length || Path.EndsInDirectorySeparator(locked) || path[locked.Length] == Path.DirectorySeparatorChar);
}

/// <summary>匯出進度。</summary>
public sealed record ExportProgress(long WrittenRows, long TotalRows);

/// <summary>匯出失敗的原因。不含路徑、SQL 或資料內容。</summary>
public enum ExportFailureReason
{
    /// <summary>目的檔已存在，且使用者未同意覆寫。</summary>
    DestinationExists,

    /// <summary>目的檔實際指向受保護的檔案。</summary>
    DestinationProtected,
    DestinationInUse,
    DirectoryNotFound,
    AccessDenied,
    DiskFull,
    WriteFailure,

    /// <summary>無法讀取工作階段。</summary>
    QueryFailure,

    /// <summary>文字超過 XLSX 單一儲存格的長度上限。CSV 與 JSON 沒有這項限制。</summary>
    CellTooLong,
}

/// <summary>匯出結果。只有 <see cref="Completed"/> 會改變目的檔。</summary>
public abstract record ExportOutcome
{
    private ExportOutcome()
    {
    }

    /// <summary>無法清除的暫存檔，供畫面提示使用者自行刪除。已清除時為 <see langword="null"/>。</summary>
    public string? LeftoverPath { get; init; }

    /// <param name="Rows">寫入的資料列數，不含標題。</param>
    public sealed record Completed(long Rows) : ExportOutcome;

    /// <summary>使用者取消，或工作階段在匯出期間釋放。</summary>
    public sealed record Canceled : ExportOutcome;

    public sealed record Failed(ExportFailureReason Reason) : ExportOutcome;
}

/// <summary>
/// 執行匯出。各方責任如下，005B 起依此實作：
/// <list type="bullet">
/// <item>實作先寫入目的檔同目錄的唯一暫存檔，完整寫入並關閉後才取代目的檔。取代是最後一步，此後不再回報取消。</item>
/// <item>取消或失敗時保留原目的檔，清除暫存檔後才結束工作。清除失敗時填入 <see cref="ExportOutcome.LeftoverPath"/>。</item>
/// <item>工作階段由呼叫端持有。關閉程式或以新匯入取代之前，呼叫端先取消匯出並等待工作結束，再呼叫 <see cref="ISessionStore.ReleaseAsync"/>。</item>
/// <item>未依上述順序而先釋放時，讀取會中止，實作回報 <see cref="ExportOutcome.Canceled"/>，不產生部分檔案。</item>
/// </list>
/// </summary>
public interface IExportService
{
    /// <summary>取消與預期內的失敗以結果回報，不擲出例外。</summary>
    Task<ExportOutcome> ExportAsync(
        ExportRequest request, ExportDestination destination, IProgress<ExportProgress> progress, CancellationToken cancellationToken);
}
