using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Clio.Export;

/// <summary>
/// 以磁碟區與檔案編號辨識實際檔案。連結、短檔名、替代磁碟機代號與 <c>\\?\</c> 寫法指向同一檔案時結果相同。
/// 只支援 Windows，其他系統傳回 <see langword="null"/>，只剩路徑文字的核對。
/// </summary>
internal static class FileIdentity
{
    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;

    /// <summary>檔案與其實際所在的每一層目錄。不存在或無法辨識的項目略過。</summary>
    public static HashSet<(uint Volume, ulong Index)> OfPathAndParents(string path)
    {
        var found = new HashSet<(uint, ulong)>();
        if (Of(path) is { } file)
        {
            found.Add(file);
        }

        // 先取得目錄的實際路徑，才能走訪連接點背後真正的上層目錄。
        var parent = Path.GetDirectoryName(path);
        for (var directory = parent is null ? null : FinalPath(parent) ?? parent; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (Of(directory) is { } identity)
            {
                found.Add(identity);
            }
        }

        return found;
    }

    public static (uint Volume, ulong Index)? Of(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var handle = Open(path);
        return !handle.IsInvalid && GetFileInformationByHandle(handle, out var info)
            ? (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow)
            : null;
    }

    private static string? FinalPath(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var handle = Open(path);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new char[32 * 1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        return length > 0 && length < buffer.Length ? new(buffer, 0, (int)length) : null;
    }

    /// <summary>不要求讀寫權限，因此其他程式獨占開啟的檔案也能辨識。</summary>
    private static SafeFileHandle Open(string path) =>
        CreateFileW(path, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }
}
