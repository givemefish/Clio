using Clio.Application;

namespace Clio.Import;

/// <param name="FullPath">正規化的完整路徑。</param>
/// <param name="Name">略過時顯示的名稱，資料夾內的項目為相對路徑。</param>
internal sealed record ScannedFile(string FullPath, string Name);

internal sealed record ScanResult(List<ScannedFile> Found, List<SkippedSource> Skipped, bool HasFolders);

/// <summary>展開檔案與資料夾。保留輸入順序，資料夾內依相對路徑排序，重複路徑保留首次。</summary>
internal static class SourceScanner
{
    private static readonly EnumerationOptions AllEntries = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
    };

    public static ScanResult Scan(SourceRequest request, CancellationToken cancellationToken)
    {
        var result = new ScanResult([], [], false);
        // Windows 的路徑不分大小寫。
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasFolders = false;
        foreach (var input in request.Paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = NameOf(input);
            try
            {
                var path = Normalize(input);
                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    hasFolders = true;
                    if (attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        result.Skipped.Add(new(name, SkipReason.DirectoryLink));
                    }
                    else if (!seen.Add(path))
                    {
                        result.Skipped.Add(new(name, SkipReason.Duplicate));
                    }
                    else
                    {
                        ScanFolder(path, request.Recursive, seen, result, cancellationToken);
                    }
                }
                else
                {
                    AddFile(new FileInfo(path), name, seen, result);
                }
            }
            catch (Exception exception) when (FileErrors.IsFileError(exception))
            {
                result.Skipped.Add(new(name, FileErrors.Skip(exception)));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                // 不是有效的路徑。
                result.Skipped.Add(new(name, SkipReason.NotFound));
            }
        }

        return result with { HasFolders = hasFolders };
    }

    /// <summary>完整路徑，不含 <c>\\?\</c> 前置與結尾分隔線，讓同一位置的不同寫法相等。</summary>
    internal static string Normalize(string path)
    {
        const string device = @"\\?\";
        const string deviceUnc = @"\\?\UNC\";
        if (path.StartsWith(deviceUnc, StringComparison.OrdinalIgnoreCase))
        {
            path = @"\\" + path[deviceUnc.Length..];
        }
        else if (path.StartsWith(device, StringComparison.Ordinal) && path.Length > 5 && path[5] == ':')
        {
            path = path[device.Length..];
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static void ScanFolder(
        string root, bool recursive, HashSet<string> seen, ScanResult result, CancellationToken cancellationToken)
    {
        var files = new List<(string Relative, FileInfo File)>();
        var skipped = new List<SkippedSource>();
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var folder))
        {
            try
            {
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", AllEntries))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(root, entry.FullName);
                    if (entry is FileInfo file)
                    {
                        files.Add((relative, file));
                    }
                    else if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        skipped.Add(new(relative, SkipReason.DirectoryLink));
                    }
                    else if (recursive)
                    {
                        pending.Push(entry.FullName);
                    }
                    else
                    {
                        skipped.Add(new(relative, SkipReason.Subfolder));
                    }
                }
            }
            catch (Exception exception) when (FileErrors.IsFileError(exception))
            {
                skipped.Add(new(folder == root ? NameOf(root) : Path.GetRelativePath(root, folder), FileErrors.Skip(exception)));
            }
        }

        foreach (var (relative, file) in files
            .OrderBy(f => f.Relative, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Relative, StringComparer.Ordinal))
        {
            AddFile(file, relative, seen, result);
        }

        result.Skipped.AddRange(skipped.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase));
    }

    private static void AddFile(FileInfo file, string name, HashSet<string> seen, ScanResult result)
    {
        if (!file.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase))
        {
            result.Skipped.Add(new(name, SkipReason.NotLogFile));
        }
        else if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.LinkTarget is not null)
        {
            // 只略過真正的連結。重複資料刪除等功能也使用重解析點，但內容可直接讀取。
            result.Skipped.Add(new(name, SkipReason.FileLink));
        }
        else if (!seen.Add(file.FullName))
        {
            result.Skipped.Add(new(name, SkipReason.Duplicate));
        }
        else
        {
            result.Found.Add(new(file.FullName, name));
        }
    }

    private static string NameOf(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length == 0 ? path : name;
    }
}
