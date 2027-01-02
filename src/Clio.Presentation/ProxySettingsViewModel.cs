using Clio.Application;

namespace Clio.Presentation;

/// <summary>一項已儲存的設定。</summary>
public sealed class SettingItem(string text, Action remove)
{
    public string Text { get; } = text;

    public string RemoveText { get; } = $"移除 {text}";

    public RelayCommand RemoveCommand { get; } = new(remove);

    public override string ToString() => Text;
}

/// <summary>可信網段與轉送欄位。每次加入或移除都先驗證並立即儲存，儲存失敗時清單維持原狀。</summary>
public sealed class ProxySettingsViewModel : ObservableObject
{
    private readonly IProxySettingsStore _store;

    private ProxySettings? _saved;
    private bool _isBusy;
    private bool _isDamaged;
    private string _networkInput = "";
    private string _fieldInput = "";
    private string? _networkError;
    private string? _fieldError;
    private string? _problem;

    internal ProxySettingsViewModel(IProxySettingsStore store)
    {
        _store = store;
        AddNetworkCommand = new(() => _ = AddNetworkAsync(), () => CanEdit);
        AddFieldCommand = new(() => _ = AddFieldAsync(), () => CanEdit);
        ResetCommand = new(() => _ = SaveAsync(ProxySettings.Empty), () => _isDamaged && !_isBusy);
    }

    internal event Action? SavedChanged;

    /// <summary>目前儲存的設定。尚未讀取或無法讀取時為 <see langword="null"/>。</summary>
    public ProxySettings? Saved
    {
        get => _saved;
        private set
        {
            if (!Set(ref _saved, value))
            {
                return;
            }

            Networks = value is null ? [] : [.. value.TrustedNetworks.Select((n, i) => new SettingItem(n.ToString(), () => Remove(i, null)))];
            Fields = value is null ? [] : [.. value.ForwardedFields.Select((f, i) => new SettingItem(f, () => Remove(null, i)))];
            Raise(nameof(Networks), nameof(Fields), nameof(HasNetworks), nameof(HasFields), nameof(Hint), nameof(IsAvailable));
            SavedChanged?.Invoke();
        }
    }

    public IReadOnlyList<SettingItem> Networks { get; private set; } = [];

    public IReadOnlyList<SettingItem> Fields { get; private set; } = [];

    public bool HasNetworks => Networks.Count > 0;

    public bool HasFields => Fields.Count > 0;

    /// <summary>目前設定的效果。兩份清單缺一時不會推估來源。</summary>
    public string Hint => _saved is null ? ""
        : !HasNetworks ? "沒有可信網段，所有轉送欄位都會忽略，來源 IP 就是對端 IP。"
        : !HasFields ? "沒有轉送欄位，經過可信代理的請求會標示為來源未知。"
        : "對端在可信網段內時，由右往左略過可信位址，第一個不可信的位址就是推估來源。";

    /// <summary>已讀取設定。儲存期間仍可輸入，避免失去焦點。</summary>
    public bool IsAvailable => _saved is not null;

    public bool CanEdit => _saved is not null && !_isBusy;

    public string NetworkInput
    {
        get => _networkInput;
        set
        {
            if (Set(ref _networkInput, value))
            {
                NetworkError = null;
            }
        }
    }

    public string FieldInput
    {
        get => _fieldInput;
        set
        {
            if (Set(ref _fieldInput, value))
            {
                FieldError = null;
            }
        }
    }

    public string? NetworkError { get => _networkError; private set => Set(ref _networkError, value); }

    public string? FieldError { get => _fieldError; private set => Set(ref _fieldError, value); }

    /// <summary>讀取或儲存失敗。</summary>
    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    /// <summary>無法讀取設定檔，可用空白設定取代。</summary>
    public bool IsDamaged { get => _isDamaged; private set => Set(ref _isDamaged, value); }

    public RelayCommand AddNetworkCommand { get; }

    public RelayCommand AddFieldCommand { get; }

    /// <summary>以空白設定取代無法讀取的檔案。</summary>
    public RelayCommand ResetCommand { get; }

    /// <summary>開啟設定時重新讀取，檔案可能已由使用者手動修改。</summary>
    internal async Task LoadAsync()
    {
        if (_isBusy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            Accept(await _store.LoadAsync(CancellationToken.None));
        }
        catch (Exception)
        {
            Accept(null);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>採用剛讀取的內容。無法讀取時為 <see langword="null"/>。</summary>
    internal void Accept(ProxySettings? settings)
    {
        Saved = settings;
        IsDamaged = settings is null;
        Problem = settings is null ? "無法讀取可信代理設定，匯入時不會套用。可以重新建立空白設定，原檔會被取代。" : null;
        RefreshCommands();
    }

    private async Task AddNetworkAsync()
    {
        var current = _saved!;
        var (settings, errors) = ProxySettings.TryCreate(
            [.. current.TrustedNetworks.Select(n => n.ToString()), _networkInput], current.ForwardedFields);
        NetworkError = settings is null
            ? errors[0].Kind == ProxySettingsErrorKind.TooManyNetworks
                ? $"最多 {ProxySettings.MaxNetworks} 個網段。"
                : "請輸入網段的起點與長度，例如 10.0.0.0/8 或 2001:db8::/32。單一位址請加上 /32 或 /128。"
            : settings.Equals(current) ? "清單已經有這個網段。" : null;
        if (NetworkError is null && await SaveAsync(settings!))
        {
            NetworkInput = "";
        }
    }

    private async Task AddFieldAsync()
    {
        var current = _saved!;
        var (settings, errors) = ProxySettings.TryCreate(
            current.TrustedNetworks.Select(n => n.ToString()), [.. current.ForwardedFields, _fieldInput]);
        FieldError = settings is null
            ? errors[0].Kind == ProxySettingsErrorKind.TooManyFields
                ? $"最多 {ProxySettings.MaxFields} 個欄位。"
                : $"請輸入 #Fields 中的欄名，不可包含空白，也不可超過 {ProxySettings.MaxFieldNameLength} 個字元。"
            : settings.Equals(current) ? "清單已經有這個欄位。" : null;
        if (FieldError is null && await SaveAsync(settings!))
        {
            FieldInput = "";
        }
    }

    private void Remove(int? network, int? field)
    {
        if (!CanEdit)
        {
            return;
        }

        var current = _saved!;
        _ = SaveAsync(ProxySettings.TryCreate(
            current.TrustedNetworks.Where((_, i) => i != network).Select(n => n.ToString()),
            current.ForwardedFields.Where((_, i) => i != field)).Settings!);
    }

    private async Task<bool> SaveAsync(ProxySettings settings)
    {
        SetBusy(true);
        try
        {
            await _store.SaveAsync(settings, CancellationToken.None);
            Accept(settings);
            return true;
        }
        catch (Exception)
        {
            Problem = "無法儲存可信代理設定，設定維持原狀。";
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        _isBusy = value;
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        Raise(nameof(CanEdit));
        AddNetworkCommand.Refresh();
        AddFieldCommand.Refresh();
        ResetCommand.Refresh();
    }
}
