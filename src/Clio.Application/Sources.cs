namespace Clio.Application;

/// <summary>本次匯入的一個來源檔案。</summary>
/// <param name="Id">同一次匯入內唯一。同名但不同目錄的檔案各有自己的 ID。</param>
/// <param name="Order">匯入順序，從 0 開始，也是清單的第一排序鍵。</param>
/// <param name="DisplayName">畫面顯示的名稱。同名檔案須由準備來源的一方加上可區分的文字。</param>
/// <param name="FullPath">只供開檔使用，不顯示，也不寫入診斷。</param>
public sealed record LogSource(int Id, int Order, string DisplayName, string FullPath);

/// <summary>未納入匯入的原因。</summary>
public enum SkipReason
{
    NotLogFile,
    Duplicate,
    Subfolder,
    NotFound,
    AccessDenied,
}

/// <summary>準備來源時略過的項目。</summary>
public sealed record SkippedSource(string DisplayName, SkipReason Reason);

/// <summary>去重並排序後的來源清單，以及略過的項目。</summary>
public sealed record SourcePreparation(IReadOnlyList<LogSource> Sources, IReadOnlyList<SkippedSource> Skipped);

/// <summary>把選檔、選資料夾與拖放得到的路徑整理成同一種來源清單。</summary>
public interface ISourcePreparer
{
    /// <summary>沒有可用檔案時傳回空的 <see cref="SourcePreparation.Sources"/>，不擲出例外。</summary>
    Task<SourcePreparation> PrepareAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);
}
