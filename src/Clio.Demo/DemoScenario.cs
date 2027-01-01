namespace Clio.Demo;

/// <summary>示範選檔時可選的情境。</summary>
public enum DemoScenario
{
    /// <summary>Task 001 的 A.log、B.log，共 4 筆請求、3 筆問題。</summary>
    Samples,

    /// <summary>同樣的資料，以足夠操作取消的速度匯入。</summary>
    Slow,

    /// <summary>第二個檔案無法讀取。</summary>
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

    public static string Create(DemoScenario scenario, bool folder = false) =>
        Prefix + scenario + (folder ? FolderSuffix : "");

    internal static bool TryParse(string path, out DemoScenario scenario, out bool folder)
    {
        folder = path.EndsWith(FolderSuffix, StringComparison.Ordinal);
        scenario = default;
        if (!path.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var name = path[Prefix.Length..];
        return Enum.TryParse(folder ? name[..^FolderSuffix.Length] : name, out scenario);
    }
}
