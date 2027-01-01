namespace Clio.Demo;

/// <summary>示範選檔時可選的情境。</summary>
public enum DemoScenario
{
    /// <summary>Task 001 的 A.log、B.log，共 4 筆請求、3 筆問題。</summary>
    Samples,

    /// <summary>Task 002 的多主機資料 M，7 個檔案共 18 筆請求、4 筆問題。</summary>
    MultiHost,

    /// <summary>M1 到 M3，同一台主機的三個檔案。</summary>
    SingleHost,

    /// <summary>只有 M1。</summary>
    SingleFile,

    /// <summary>不同環境的同名主機、同站台的同名檔，以及主機名稱衝突。</summary>
    Variants,

    /// <summary>A.log、B.log，以足夠操作取消的速度匯入。</summary>
    Slow,

    /// <summary>A.log、B.log，第二個檔案無法讀取。</summary>
    Failure,

    /// <summary>沒有請求也沒有問題。</summary>
    Empty,

    /// <summary>只有解析問題。</summary>
    IssuesOnly,

    /// <summary>401 筆請求，用於翻頁。</summary>
    Paging,
}

/// <summary>以虛構路徑代表情境，讓示範與日後的真實檔案走相同的契約。</summary>
public static class DemoPath
{
    private const string Prefix = "demo://";
    private const string FolderSuffix = "/folder";

    /// <summary>選檔對話框傳回的路徑。</summary>
    public static string Create(DemoScenario scenario, bool folder = false) =>
        Prefix + scenario + (folder ? FolderSuffix : "");

    internal static bool TryParse(string path, out DemoScenario scenario, out bool folder)
    {
        folder = path.EndsWith(FolderSuffix, StringComparison.Ordinal);
        scenario = default;
        return path.StartsWith(Prefix, StringComparison.Ordinal)
            && Enum.TryParse(path[Prefix.Length..].Split('/')[0], out scenario);
    }

    /// <summary>來源檔案的路徑，記錄情境與檔案索引。</summary>
    internal static string ForFile(DemoScenario scenario, int index) => $"{Prefix}{scenario}/{index}";

    internal static bool TryParseFile(string path, out DemoScenario scenario, out int index)
    {
        index = 0;
        return TryParse(path, out scenario, out _) && int.TryParse(path[(path.LastIndexOf('/') + 1)..], out index);
    }
}
