using System.IO;
using System.Windows;
using Clio.GeoIp;
using Clio.Import;
using Clio.Presentation;
using Clio.Storage;

namespace Clio.Desktop;

public partial class App : System.Windows.Application
{
    private static readonly TimeSpan CleanupLimit = TimeSpan.FromSeconds(5);

    private DuckDbSessionStore? _store;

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

        // 唯一的組裝處。暫存與規則都在目前使用者的本機範圍，首次使用時才建立。
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clio");
        var rules = new JsonSourceRuleStore(Path.Combine(data, "rules.json"));
        _store = new DuckDbSessionStore(Path.Combine(data, "Sessions"));
        var picker = new FileSourcePicker();
        var shell = new ShellViewModel(
            picker, new SourcePreparer(rules), new ImportService(_store, rules), _store,
            sessions: _store, rules: rules, analysis: _store,
            proxies: new JsonProxySettingsStore(Path.Combine(data, "proxy.json")),
            geo: new GeoDatabaseViewModel(new MmdbLocator(), new JsonGeoSettingsStore(Path.Combine(data, "geoip.json")), picker));
        new MainWindow(shell).Show();
        _ = shell.RestoreSettingsAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 主視窗關閉時已清理。登出或關機會略過該流程，在此限時補做。
        if (_store is { } store)
        {
            Task.Run(() => store.DisposeAsync().AsTask()).Wait(CleanupLimit);
        }

        base.OnExit(e);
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
