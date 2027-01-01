using System.Windows;
using Clio.Demo;
using Clio.Desktop.Demo;
using Clio.Presentation;

namespace Clio.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyColors();
        SystemParameters.StaticPropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SystemParameters.HighContrast))
            {
                ApplyColors();
            }
        };

        // 唯一的組裝處。002C 在這裡換成真實的選檔、匯入與查詢服務。
        var demo = new DemoBackend();
        new MainWindow(new ShellViewModel(new DemoSourcePicker(), demo, demo, demo)).Show();
    }

    private void ApplyColors()
    {
        var name = SystemParameters.HighContrast ? "HighContrast" : "Colors";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/Clio;component/Themes/{name}.xaml", UriKind.Relative),
        };
    }
}
