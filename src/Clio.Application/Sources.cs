namespace Clio.Application;

/// <summary>主機歸屬的依據，由上而下為優先順序。</summary>
public enum HostEvidence
{
    /// <summary>本次手動指定。主機為 <see langword="null"/> 時代表使用者清空，保持未指定。</summary>
    Manual,

    /// <summary>檔案中一致的 <c>s-computername</c>。</summary>
    ComputerName,

    /// <summary>使用者設定的資料夾規則。</summary>
    FolderRule,

    /// <summary>UNC 路徑的伺服器名稱。可能是集中存放的檔案伺服器，只能視為推估。</summary>
    UncServer,

    /// <summary><c>s-ip</c> 的本機對照表。</summary>
    ServerIpMap,

    /// <summary>無法辨識，或已關閉自動辨識。</summary>
    None,
}

/// <summary>來源的環境、主機與站台。缺值為 <see langword="null"/>，不使用「未指定」等顯示文字。</summary>
/// <param name="Environment">環境。</param>
/// <param name="Host">主機。</param>
/// <param name="Site">站台。</param>
/// <param name="Evidence">主機的判定依據。</param>
/// <param name="HasConflict">已知同一依據對應多台主機。未手動指定時主機為 <see langword="null"/>。手動指定、清空或關閉自動辨識後仍保留此標記。</param>
/// <param name="HasSiteConflict">檔案含有多個不同的 <c>s-sitename</c>。未手動指定時站台為 <see langword="null"/>。</param>
public sealed record SourceAttribution(
    string? Environment, string? Host, string? Site, HostEvidence Evidence, bool HasConflict = false, bool HasSiteConflict = false)
{
    public static readonly SourceAttribution Unknown = new(null, null, null, HostEvidence.None);
}

/// <summary>本次匯入的一個來源檔案。</summary>
/// <param name="Id">同一次匯入內唯一。同名但不同目錄的檔案各有自己的 ID。</param>
/// <param name="Order">匯入順序，從 0 開始且不重複，也是同時刻請求與問題清單的排序鍵。</param>
/// <param name="DisplayName">檔名。同組重名時由畫面附加來源序號。</param>
/// <param name="FullPath">正規化的完整路徑，供開檔、去重與辨識資料夾使用。比對時不分大小寫。不寫入工作階段或診斷。</param>
/// <param name="PreviewPath">供確認表格與匯入後的變動提示顯示的路徑，可為相對路徑。</param>
/// <param name="Attribution">目前的歸屬。</param>
public sealed record LogSource(
    int Id, int Order, string DisplayName, string FullPath, string PreviewPath, SourceAttribution Attribution)
{
    /// <summary>匯入時是否以完整檔案核對主機。關閉自動辨識時為 <see langword="false"/>。</summary>
    public bool DetectHost { get; init; } = true;

    /// <summary>站台由使用者指定或清空，匯入時不以檔案內容取代。</summary>
    public bool IsSiteManual { get; init; }

    /// <summary>預覽範圍內唯一的 <c>s-ip</c>，可供建立 IP 對照。沒有或不只一個時為 <see langword="null"/>。</summary>
    public string? ServerIp { get; init; }

    /// <summary>檔案所在的完整資料夾，是對應規則的識別。不同根目錄下的相同相對路徑不會混淆。</summary>
    public string Folder
    {
        get
        {
            var folder = FullPath[..Math.Max(0, FullPath.LastIndexOfAny(['\\', '/']))];
            // 磁碟根目錄須保留分隔線，「C:」代表的是該磁碟的目前目錄。
            return folder.EndsWith(':') ? folder + '\\' : folder;
        }
    }
}

/// <summary>未納入匯入的原因。</summary>
public enum SkipReason
{
    NotLogFile,
    Duplicate,

    /// <summary>已關閉遞迴搜尋。</summary>
    Subfolder,

    /// <summary>目錄連結或重解析點，略過以避免迴圈。</summary>
    DirectoryLink,
    NotFound,
    AccessDenied,

    /// <summary>檔案捷徑連結。實際檔案可直接選取。</summary>
    FileLink,
    FileInUse,

    /// <summary>其他讀取錯誤。</summary>
    Unreadable,
}

/// <summary>準備來源時略過的項目。</summary>
public sealed record SkippedSource(string DisplayName, SkipReason Reason);

/// <summary>準備來源的輸入。</summary>
/// <param name="Paths">檔案與資料夾，依使用者選擇的順序。</param>
/// <param name="Recursive">是否搜尋子資料夾。</param>
/// <param name="DetectHosts">是否自動辨識主機。關閉時主機為 <see langword="null"/>，環境與站台不受影響。</param>
public sealed record SourceRequest(IReadOnlyList<string> Paths, bool Recursive = true, bool DetectHosts = true);

/// <summary>去重並排序後的來源清單，以及略過的項目。</summary>
/// <param name="Sources">待確認的來源。</param>
/// <param name="Skipped">略過的項目。</param>
/// <param name="HasFolders">輸入是否包含資料夾。畫面據此決定是否提供遞迴選項。</param>
public sealed record SourcePreparation(
    IReadOnlyList<LogSource> Sources, IReadOnlyList<SkippedSource> Skipped, bool HasFolders)
{
    /// <summary>這次辨識採用的本機規則。</summary>
    public SourceRules Rules { get; init; } = SourceRules.Empty;

    /// <summary>無法讀取已儲存的規則，這次未套用。</summary>
    public bool RulesUnavailable { get; init; }
}

/// <summary>把選檔、選資料夾與拖放得到的路徑整理成同一種來源清單。</summary>
public interface ISourcePreparer
{
    /// <summary>沒有可用檔案時傳回空的 <see cref="SourcePreparation.Sources"/>，不擲出例外。</summary>
    Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken);
}
