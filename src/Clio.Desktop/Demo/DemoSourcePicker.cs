using System.Windows;
using Clio.Demo;
using Clio.Presentation;

namespace Clio.Desktop.Demo;

/// <summary>以情境清單代替系統的選檔對話框，不讀取檔案。</summary>
internal sealed class DemoSourcePicker : ISourcePicker
{
    public Task<IReadOnlyList<string>> PickFilesAsync() => Pick(folder: false);

    public Task<IReadOnlyList<string>> PickFolderAsync() => Pick(folder: true);

    private static Task<IReadOnlyList<string>> Pick(bool folder)
    {
        var dialog = new DemoPickerWindow(folder) { Owner = System.Windows.Application.Current.MainWindow };
        IReadOnlyList<string> paths = dialog.ShowDialog() == true ? [DemoPath.Create(dialog.Scenario, folder)] : [];
        return Task.FromResult(paths);
    }
}
