namespace Clio.Presentation;

/// <summary>「來源設定」畫面：可信代理與地理資料庫。開啟期間不能開檔或匯入。</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly Func<bool> _canOpen;
    private bool _isOpen;
    private bool _isOutdated;

    internal SettingsViewModel(ProxySettingsViewModel? proxy, GeoDatabaseViewModel? geo, Func<bool> canOpen)
    {
        (Proxy, Geo, _canOpen) = (proxy, geo, canOpen);
        OpenCommand = new(Open, () => IsAvailable && !_isOpen && _canOpen());
        CloseCommand = new(() => IsOpen = false, () => _isOpen);
    }

    public ProxySettingsViewModel? Proxy { get; }

    public GeoDatabaseViewModel? Geo { get; }

    public bool IsAvailable => Proxy is not null || Geo is not null;

    public bool HasProxy => Proxy is not null;

    public bool HasGeo => Geo is not null;

    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (Set(ref _isOpen, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>目前的結果採用不同的代理設定，重新匯入後才會套用新設定。</summary>
    public bool IsOutdated { get => _isOutdated; internal set => Set(ref _isOutdated, value); }

    public RelayCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    internal void Refresh()
    {
        OpenCommand.Refresh();
        CloseCommand.Refresh();
    }

    private void Open()
    {
        IsOpen = true;
        _ = Proxy?.LoadAsync();
    }
}
