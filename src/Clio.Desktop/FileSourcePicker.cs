using Clio.Presentation;
using Microsoft.Win32;

namespace Clio.Desktop;

/// <summary>系統的選檔與選資料夾對話框。不加入 Windows 的最近使用清單。</summary>
internal sealed class FileSourcePicker : ISourcePicker, IGeoDatabasePicker
{
    public Task<IReadOnlyList<string>> PickFilesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "開啟檔案",
            Filter = "IIS 記錄 (*.log)|*.log|所有檔案 (*.*)|*.*",
            Multiselect = true,
            AddToRecent = false,
        };
        return Task.FromResult<IReadOnlyList<string>>(Show(dialog) ? dialog.FileNames : []);
    }

    public Task<IReadOnlyList<string>> PickFolderAsync()
    {
        var dialog = new OpenFolderDialog { Title = "開啟資料夾", Multiselect = true, AddToRecent = false };
        return Task.FromResult<IReadOnlyList<string>>(Show(dialog) ? dialog.FolderNames : []);
    }

    public Task<string?> PickGeoDatabaseAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇地理資料庫",
            Filter = "MaxMind DB (*.mmdb)|*.mmdb|所有檔案 (*.*)|*.*",
            AddToRecent = false,
        };
        return Task.FromResult(Show(dialog) ? dialog.FileName : null);
    }

    private static bool Show(CommonDialog dialog) => dialog.ShowDialog(System.Windows.Application.Current.MainWindow) == true;
}
