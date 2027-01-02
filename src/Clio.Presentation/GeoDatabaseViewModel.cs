using System.Globalization;
using Clio.Application;

namespace Clio.Presentation;

/// <summary>選擇地理資料庫檔。實作只負責對話框。</summary>
public interface IGeoDatabasePicker
{
    /// <summary>使用者取消時傳回 <see langword="null"/>。</summary>
    Task<string?> PickGeoDatabaseAsync();
}

/// <summary>地理資料庫的選擇、停用與單筆查詢。與匯入無關，失敗也不影響其他功能。</summary>
public sealed class GeoDatabaseViewModel : ObservableObject
{
    private readonly IGeoLocator _locator;
    private readonly IGeoSettingsStore _settings;
    private readonly IGeoDatabasePicker _picker;

    private CancellationTokenSource? _opening;
    private bool _isSelecting;
    private bool _isRemembered;
    private bool _isShutDown;
    private string? _problem;

    public GeoDatabaseViewModel(IGeoLocator locator, IGeoSettingsStore settings, IGeoDatabasePicker picker)
    {
        _locator = locator;
        _settings = settings;
        _picker = picker;
        ChooseCommand = new(() => _ = ChooseAsync(), () => CanChange);
        DisableCommand = new(() => _ = DisableAsync(), () => CanChange && (Database is not null || _isRemembered));
        CancelCommand = new(() => _opening?.Cancel(), () => IsOpening);
    }

    /// <summary>資料庫已啟用、更換、停用或載入失敗，先前的查詢結果不再適用。</summary>
    internal event Action? Changed;

    /// <summary>使用中的資料庫。停用時為 <see langword="null"/>。</summary>
    public GeoDatabaseInfo? Database => _locator.Current;

    public bool IsOpening => _opening is not null;

    private bool CanChange => !IsOpening && !_isSelecting && !_isShutDown;

    public string StateText => IsOpening ? "正在載入資料庫…" : Database is null ? "未啟用，不查詢位置。" : "已啟用，查詢全程在這台電腦進行。";

    /// <summary>版本、來源與授權提示。停用時為空。</summary>
    public IReadOnlyList<FieldLine> Facts => Database is not { } database ? [] :
    [
        new("資料庫", database.Type),
        new("建置日期", database.BuiltAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        .. database.Description is { } description ? [new FieldLine("說明", description)] : Array.Empty<FieldLine>(),
        .. database.License is { } license
            ? [new("提供者", license.Provider), new("來源標示", license.Attribution), new("授權", license.Terms), new("說明網頁", license.Url)]
            : new FieldLine[] { new("授權", "無法由檔案判斷來源與授權，請自行向提供者確認。") },
    ];

    /// <summary>上一次操作的問題，沒有時為 <see langword="null"/>。</summary>
    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public RelayCommand ChooseCommand { get; }

    /// <summary>停用並忘記檔案位置。</summary>
    public RelayCommand DisableCommand { get; }

    public RelayCommand CancelCommand { get; }

    /// <summary>程式啟動時在背景載入上次啟用的檔案。從未啟用時不做任何事。</summary>
    public async Task RestoreAsync()
    {
        string? path;
        try
        {
            path = await _settings.LoadAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            _isRemembered = true;
            Problem = "無法讀取上次選擇的資料庫位置，請重新選擇。";
            RaiseState();
            return;
        }

        if (path is null || !CanChange || Database is not null)
        {
            return;
        }

        _isRemembered = true;
        await OpenAsync(path, isRestoring: true);
    }

    /// <summary>程式關閉時呼叫。載入可能卡在網路路徑，因此不等待。</summary>
    internal void ShutDown()
    {
        _isShutDown = true;
        _opening?.Cancel();
        RefreshCommands();
        _ = _locator.DisposeAsync().AsTask();
    }

    internal Task<GeoLocation> LocateAsync(ClientOrigin origin, CancellationToken cancellationToken) =>
        _locator.LocateAsync(origin, cancellationToken);

    private async Task ChooseAsync()
    {
        _isSelecting = true;
        RefreshCommands();
        string? path;
        try
        {
            path = await _picker.PickGeoDatabaseAsync();
        }
        finally
        {
            _isSelecting = false;
            RefreshCommands();
        }

        if (path is not null && CanChange)
        {
            await OpenAsync(path, isRestoring: false);
        }
    }

    private async Task OpenAsync(string path, bool isRestoring)
    {
        using var cancellation = new CancellationTokenSource();
        _opening = cancellation;
        Problem = null;
        RaiseState();
        string? problem = null;
        try
        {
            var result = await _locator.OpenAsync(path, cancellation.Token);
            if (result.Failure is { } failure)
            {
                problem = (isRestoring ? "無法載入上次選擇的資料庫：" : "無法啟用選擇的檔案：") + SourceText.Failure(failure) + KeptText;
            }
            else if (!isRestoring)
            {
                problem = await SaveAsync(path) ? null : "已啟用，但無法記住這個檔案，下次啟動時須重新選擇。";
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            problem = "已取消載入。" + KeptText;
        }
        catch (Exception)
        {
            problem = "無法啟用選擇的檔案。" + KeptText;
        }

        _opening = null;
        Problem = problem;
        RaiseState();
        Changed?.Invoke();
    }

    private string KeptText => Database is null ? "" : "仍使用原本的資料庫。";

    private async Task DisableAsync()
    {
        _isSelecting = true;
        RefreshCommands();
        try
        {
            await _locator.CloseAsync();
            Problem = await SaveAsync(null) ? null : "已停用，但無法更新設定，下次啟動時可能會再次啟用。";
        }
        finally
        {
            _isSelecting = false;
            RaiseState();
            Changed?.Invoke();
        }
    }

    private async Task<bool> SaveAsync(string? path)
    {
        try
        {
            await _settings.SaveAsync(path, CancellationToken.None);
            _isRemembered = path is not null;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void RaiseState()
    {
        Raise(nameof(Database), nameof(IsOpening), nameof(StateText), nameof(Facts));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        ChooseCommand.Refresh();
        DisableCommand.Refresh();
        CancelCommand.Refresh();
    }
}
