using System.IO;
using Clio.Application;
using Clio.Presentation;
using Microsoft.Win32;

namespace Clio.Desktop;

/// <summary>系統的選檔、選資料夾與存檔對話框。不加入 Windows 的最近使用清單。</summary>
internal sealed class FileSourcePicker : ISourcePicker, IGeoDatabasePicker, IExportPicker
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

    public Task<ExportTarget?> PickAsync(string suggestedName, ExportFormat format)
    {
        var extension = Path.GetExtension(suggestedName);
        var name = format switch { ExportFormat.Csv => "CSV", ExportFormat.Json => "JSON", _ => "Excel 活頁簿" };
        var dialog = new SaveFileDialog
        {
            Title = "匯出",
            FileName = suggestedName,
            DefaultExt = extension,
            Filter = $"{name} (*{extension})|*{extension}",
            // 檔案已存在時，由系統對話框請使用者確認取代。
            OverwritePrompt = true,
            AddToRecent = false,
        };
        return Task.FromResult(Show(dialog) ? new ExportTarget(dialog.FileName, File.Exists(dialog.FileName)) : null);
    }

    private static bool Show(CommonDialog dialog) => dialog.ShowDialog(System.Windows.Application.Current.MainWindow) == true;
}
