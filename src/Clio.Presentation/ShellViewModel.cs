using Clio.Application;

namespace Clio.Presentation;

public enum ShellPhase
{
    /// <summary>尚無結果，顯示拖放區。</summary>
    Empty,

    /// <summary>正在列出檔案並辨識歸屬，可以取消。</summary>
    Preparing,

    /// <summary>來源已整理，等待使用者確認。</summary>
    Prepared,

    Importing,

    /// <summary>已要求取消，等待資源釋放。</summary>
    Canceling,

    Results,
}

public enum NoticeKind
{
    Information,
    Warning,
    Error,
}

/// <summary>工具列下方的通知。</summary>
/// <param name="Kind">嚴重程度。</param>
/// <param name="Title">標題。</param>
/// <param name="Message">說明。</param>
/// <param name="CanRetry">是否提供重試匯入。</param>
/// <param name="Details">需要逐項核對的內容。</param>
public sealed record Notice(NoticeKind Kind, string Title, string Message, bool CanRetry = false, IReadOnlyList<string>? Details = null)
{
    public bool HasDetails => Details is { Count: > 0 };
}

/// <summary>選擇檔案或資料夾。實作只負責對話框。</summary>
public interface ISourcePicker
{
    /// <summary>使用者取消時傳回空清單。</summary>
    Task<IReadOnlyList<string>> PickFilesAsync();

    /// <inheritdoc cref="PickFilesAsync"/>
    Task<IReadOnlyList<string>> PickFolderAsync();
}

/// <summary>主視窗的狀態。同一時間最多一個匯入工作。</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly ISourcePicker _picker;
    private readonly ISourcePreparer _preparer;
    private readonly IImportService _importer;
    private readonly ILogQueryService _queries;
    private readonly TimeZoneSelection _timeZone;
    private readonly ISessionStore? _sessions;
    private readonly ISourceRuleStore? _rules;
    private readonly IAnalysisQueryService? _analysis;
    private readonly IProxySettingsStore? _proxies;
    private readonly GeoDatabaseViewModel? _geo;
    private readonly ExportServices? _exports;

    private bool _isSelecting;
    private CancellationTokenSource? _prepareCancellation;
    private CancellationTokenSource? _importCancellation;
    private Task _import = Task.CompletedTask;
    private bool _isShuttingDown;
    private SessionId? _session;
    private ProxySettings? _sessionProxies;
    private bool _wasOutdated;
    private ImportRequest? _lastRequest;
    private ShellPhase _phase;
    private Notice? _notice;
    private PreparationViewModel? _preparation;
    private ImportProgress _progress = new("", 0, 0, 0, 0);
    private ExplorerViewModel? _explorer;
    private ExportViewModel? _export;
    // 目前結果的輸入檔，匯出時不可覆寫。
    private IReadOnlyList<string> _inputs = [];

    /// <summary>準備時間超過此值才切換到等待畫面，避免畫面閃動。</summary>
    private static readonly TimeSpan PreparingDelay = TimeSpan.FromMilliseconds(200);

    /// <param name="picker">選檔對話框。</param>
    /// <param name="preparer">整理來源。</param>
    /// <param name="importer">匯入。</param>
    /// <param name="queries">查詢已發布的結果。</param>
    /// <param name="zone">顯示時區，預設為本機時區。</param>
    /// <param name="sessions">釋放被取代的工作階段。結果不需要釋放時可省略。</param>
    /// <param name="rules">移除已儲存的規則。沒有規則功能時可省略。</param>
    /// <param name="analysis">統計已發布的結果。省略時不顯示趨勢與統計。</param>
    /// <param name="proxies">每次匯入開始時讀取的可信代理設定。省略時不信任任何代理。</param>
    /// <param name="geo">地理資料庫。省略時明細不查詢位置。</param>
    /// <param name="exports">匯出。省略時不顯示匯出。</param>
    public ShellViewModel(
        ISourcePicker picker, ISourcePreparer preparer, IImportService importer, ILogQueryService queries, TimeZoneInfo? zone = null,
        ISessionStore? sessions = null, ISourceRuleStore? rules = null, IAnalysisQueryService? analysis = null,
        IProxySettingsStore? proxies = null, GeoDatabaseViewModel? geo = null, ExportServices? exports = null)
    {
        _exports = exports;
        _proxies = proxies;
        _geo = geo;
        _sessions = sessions;
        _rules = rules;
        _analysis = analysis;
        _picker = picker;
        _preparer = preparer;
        _importer = importer;
        _queries = queries;
        _timeZone = new(zone ?? TimeZoneInfo.Local);

        OpenFilesCommand = new(() => _ = SelectAsync(_picker.PickFilesAsync), () => CanOpen);
        OpenFolderCommand = new(() => _ = SelectAsync(_picker.PickFolderAsync), () => CanOpen);
        StartImportCommand = new(() => Import(_preparation!.CreateRequest()),
            () => _phase == ShellPhase.Prepared && CanOpen && _preparation is { CanStart: true });
        BackCommand = new(GoBack, () => _phase == ShellPhase.Prepared);
        CancelImportCommand = new(Cancel, () => _phase is ShellPhase.Importing or ShellPhase.Preparing);
        RetryImportCommand = new(() => Import(_lastRequest!), () => CanOpen && _notice is { CanRetry: true });
        DismissNoticeCommand = new(() => Notice = null);

        Settings = new(proxies is null ? null : new(proxies), geo, () => CanOpen);
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsOpen))
            {
                OnSettingsToggled();
            }
        };
        if (Settings.Proxy is { } proxy)
        {
            proxy.SavedChanged += CompareProxies;
        }
    }

    public ShellPhase Phase
    {
        get => _phase;
        private set
        {
            if (Set(ref _phase, value))
            {
                Raise(nameof(IsEmpty), nameof(IsPrepared), nameof(IsBusy), nameof(IsResults), nameof(IsPreparing),
                    nameof(BusyTitle), nameof(ProgressText), nameof(CancelText));
                RefreshCommands();
            }
        }
    }

    public bool IsEmpty => _phase == ShellPhase.Empty;

    public bool IsPrepared => _phase == ShellPhase.Prepared;

    public bool IsPreparing => _phase == ShellPhase.Preparing;

    /// <summary>辨識中、匯入中或取消中。</summary>
    public bool IsBusy => _phase is ShellPhase.Preparing or ShellPhase.Importing or ShellPhase.Canceling;

    public bool IsResults => _phase == ShellPhase.Results;

    /// <summary>來源設定。沒有提供設定服務時不顯示。</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>可以開檔或接受拖放。</summary>
    public bool CanOpen => !_isSelecting && !IsBusy && !_isShuttingDown && !Settings.IsOpen && _export is null;

    public Notice? Notice
    {
        get => _notice;
        private set
        {
            if (Set(ref _notice, value))
            {
                RetryImportCommand.Refresh();
            }
        }
    }

    public PreparationViewModel? Preparation { get => _preparation; private set => Set(ref _preparation, value); }

    public ImportProgress Progress
    {
        get => _progress;
        private set
        {
            if (Set(ref _progress, value))
            {
                Raise(nameof(BusyTitle), nameof(ProgressText));
            }
        }
    }

    public string BusyTitle => _phase == ShellPhase.Canceling
        ? "正在取消"
        : IsPreparing ? "正在檢查檔案"
        : _progress.CurrentFile.Length == 0 ? "正在匯入" : $"正在匯入 {_progress.CurrentFile}";

    public string CancelText => IsPreparing ? "取消" : "取消匯入";

    public string ProgressText => IsPreparing
        ? "正在列出檔案，並從檔案開頭辨識主機與站台。"
        : $"已完成 {_progress.CompletedFiles} / {_progress.TotalFiles} 個檔案，已處理 {DisplayText.Grouped(_progress.RequestCount)} 筆請求、{DisplayText.Grouped(_progress.IssueCount)} 筆解析問題";

    /// <summary>上一次成功的結果。匯入、取消與失敗都不會清除。</summary>
    public ExplorerViewModel? Explorer { get => _explorer; private set => Set(ref _explorer, value); }

    /// <summary>開啟中的匯出畫面，關閉時為 <see langword="null"/>。開啟期間不能開檔或匯入，因此工作階段與條件都不會改變。</summary>
    public ExportViewModel? Export
    {
        get => _export;
        private set
        {
            if (Set(ref _export, value))
            {
                Raise(nameof(IsExportOpen));
                RefreshCommands();
            }
        }
    }

    public bool IsExportOpen => _export is not null;

    public RelayCommand OpenFilesCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public RelayCommand StartImportCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand CancelImportCommand { get; }

    public RelayCommand RetryImportCommand { get; }

    public RelayCommand DismissNoticeCommand { get; }

    private ShellPhase RestingPhase => _explorer is null ? ShellPhase.Empty : ShellPhase.Results;

    /// <summary>拖放與選檔走同一個準備流程。</summary>
    public Task DropAsync(IReadOnlyList<string> paths) => SelectAsync(() => Task.FromResult(paths));

    private async Task SelectAsync(Func<Task<IReadOnlyList<string>>> pick)
    {
        if (!CanOpen)
        {
            return;
        }

        SetSelecting(true);
        var previous = _phase;
        using var cancellation = new CancellationTokenSource();
        try
        {
            var paths = await pick();
            if (paths.Count == 0)
            {
                return;
            }

            var request = new SourceRequest(paths);
            _prepareCancellation = cancellation;
            // 網路路徑可能無法立即中止開檔。準備階段只讀取檔案，因此取消後不必等待。
            var preparing = _preparer.PrepareAsync(request, cancellation.Token).WaitAsync(cancellation.Token);
            if (!preparing.IsCompleted && await Task.WhenAny(preparing, Task.Delay(PreparingDelay)) != preparing)
            {
                Phase = ShellPhase.Preparing;
            }

            var preparation = await preparing;
            if (preparation.Sources.Count == 0)
            {
                Phase = previous;
                var reasons = string.Join("、", preparation.Skipped.Take(3).Select(s => $"{s.DisplayName}（{DisplayText.Skip(s.Reason)}）"))
                    + (preparation.Skipped.Count > 3 ? $"等 {preparation.Skipped.Count} 個項目" : "");
                Notice = new(NoticeKind.Warning, "沒有可匯入的檔案",
                    reasons.Length == 0 ? "請選擇 .log 檔案，或包含 .log 檔案的資料夾。" : $"已略過 {reasons}。");
                return;
            }

            Notice = null;
            _preparation?.Cancel();
            Preparation = new(_preparer, request, preparation, _explorer is not null, () => StartImportCommand.Refresh(), _rules);
            Phase = ShellPhase.Prepared;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Phase = previous;
        }
        catch (Exception)
        {
            Phase = previous;
            Notice = new(NoticeKind.Error, "無法準備檔案", "請重新選擇檔案或資料夾。");
        }
        finally
        {
            _prepareCancellation = null;
            SetSelecting(false);
        }
    }

    private void Import(ImportRequest request)
    {
        _preparation?.Cancel();
        _import = ImportAsync(request);
    }

    private async Task ImportAsync(ImportRequest request)
    {
        using var cancellation = new CancellationTokenSource();
        _importCancellation = cancellation;
        _lastRequest = request;
        Notice = null;
        Progress = new("", 0, request.Sources.Count, 0, 0);
        Phase = ShellPhase.Importing;

        ImportOutcome outcome;
        var proxiesUnavailable = false;
        try
        {
            if (_proxies is not null)
            {
                // 讀取後即固定，匯入途中的變更只影響下一次匯入。重試時重新讀取。
                try
                {
                    request = request with { ProxySettings = await _proxies.LoadAsync(cancellation.Token) };
                    Settings.Proxy!.Accept(request.ProxySettings);
                }
                catch (Exception) when (!cancellation.IsCancellationRequested)
                {
                    proxiesUnavailable = true;
                    Settings.Proxy!.Accept(null);
                }
            }

            var progress = new ContextProgress<ImportProgress>(value =>
            {
                // 結束後才送達的進度不屬於目前的工作。
                if (_importCancellation == cancellation)
                {
                    Progress = value;
                }
            });
            outcome = await _importer.ImportAsync(request, progress, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = new ImportOutcome.Canceled();
        }
        catch (Exception)
        {
            outcome = new ImportOutcome.Failed(ImportFailureReason.Unknown, null);
        }

        _importCancellation = null;
        SessionId? replaced = null;
        switch (outcome)
        {
            case ImportOutcome.Completed completed:
                _explorer?.Deactivate();
                Explorer = new(_queries, completed.Session, _timeZone, _analysis, _geo, _exports is null ? null : OpenExport);
                _inputs = [.. request.Sources.Select(s => s.FullPath)];
                replaced = _session;
                _session = completed.Session.Id;
                _sessionProxies = completed.Session.ProxySettings;
                CompareProxies();
                Notice = Describe(request, completed, proxiesUnavailable);
                break;
            case ImportOutcome.Canceled:
                Notice = new(NoticeKind.Information, "匯入已取消", "本次資料已捨棄。" + KeptText);
                break;
            case ImportOutcome.Failed failed:
                Notice = new(NoticeKind.Error,
                    failed.FileName is null ? "匯入失敗" : $"無法匯入 {failed.FileName}",
                    DisplayText.Failure(failed.Reason) + KeptText,
                    CanRetry: true);
                break;
        }

        Phase = RestingPhase;
        await ReleaseAsync(replaced);
    }

    /// <summary>釋放被取代的結果，並提示無法刪除的暫存。查詢在此之前已經失效。</summary>
    private async Task ReleaseAsync(SessionId? replaced)
    {
        if (_sessions is null)
        {
            return;
        }

        if (replaced is { } session)
        {
            await _sessions.ReleaseAsync(session);
        }

        if (_sessions.UncleanedDirectories is { Count: > 0 } directories && !_isShuttingDown)
        {
            const string text = "部分暫存資料夾無法刪除，下次匯入或關閉程式時會再試。";
            Notice = _notice is { } notice
                ? notice with { Message = notice.Message + text, Details = [.. notice.Details ?? [], .. directories] }
                : new(NoticeKind.Warning, "暫存未清除", text, Details: directories);
        }
    }

    /// <summary>發布摘要中需要使用者留意的部分，沒有時為 <see langword="null"/>。</summary>
    private static Notice? Describe(ImportRequest request, ImportOutcome.Completed completed, bool proxiesUnavailable)
    {
        var changed = completed.ChangedSources;
        if (changed.Count == 0 && !completed.RulesNotSaved && !proxiesUnavailable)
        {
            return null;
        }

        var before = request.Sources.ToDictionary(s => s.Id);
        var after = completed.Session.Sources.ToDictionary(s => s.SourceId, s => s.Attribution);
        return new(
            NoticeKind.Warning,
            "匯入完成，有項目需要確認",
            (changed.Count > 0 ? $"讀完整個檔案後，{changed.Count} 個來源的歸屬與確認時不同。" : "")
                + (completed.RulesNotSaved ? "對應規則未能儲存，匯入結果不受影響。" : "")
                + (proxiesUnavailable ? "無法讀取可信代理設定，這次未套用，來源 IP 一律以直接連線判讀。" : ""),
            Details: [.. changed.Select(id => $"{before[id].PreviewPath}：{DisplayText.Change(before[id].Attribution, after[id])}")]);
    }

    /// <summary>
    /// 關閉程式前呼叫。取消進行中的工作，等待資源釋放後清除所有暫存。
    /// </summary>
    /// <returns>仍無法刪除的暫存資料夾與匯出暫存檔。</returns>
    public async Task<IReadOnlyList<string>> ShutDownAsync()
    {
        _isShuttingDown = true;
        RefreshCommands();
        _prepareCancellation?.Cancel();
        _preparation?.Cancel();
        if (_phase == ShellPhase.Importing)
        {
            Cancel();
        }

        await _import;
        // 匯出仍在讀取工作階段，須先結束才能釋放。
        IReadOnlyList<string> leftover = await StopExportAsync() is { } path ? [path] : [];
        _explorer?.Deactivate();
        _geo?.ShutDown();
        if (_sessions is null)
        {
            return leftover;
        }

        await _sessions.DisposeAsync();
        return [.. leftover, .. _sessions.UncleanedDirectories];
    }

    /// <summary>取消匯出並等待暫存檔清除。不需要 UI 執行緒，登出或關機時可以直接等待。</summary>
    /// <returns>無法刪除的暫存檔。</returns>
    public Task<string?> StopExportAsync() => _export?.StopAsync() ?? Task.FromResult<string?>(null);

    private void OpenExport(ExportContext context)
    {
        if (_phase == ShellPhase.Results && CanOpen)
        {
            Export = new(_exports!, context, _inputs, () => Export = null);
        }
    }

    /// <summary>標示目前結果是否仍採用已儲存的代理設定。</summary>
    private void CompareProxies()
    {
        var outdated = _explorer is not null && Settings.Proxy is { Saved: { } saved } && !saved.Equals(_sessionProxies);
        Settings.IsOutdated = outdated;
        if (_explorer is not null)
        {
            _explorer.IsProxyOutdated = outdated;
        }
    }

    /// <summary>程式啟動後呼叫，在背景載入上次啟用的地理資料庫。失敗時提示一次，不影響匯入。</summary>
    public async Task RestoreSettingsAsync()
    {
        if (_geo is null)
        {
            return;
        }

        await _geo.RestoreAsync();
        if (_geo is { Database: null, Problem: { } problem } && !_isShuttingDown && !Settings.IsOpen && _notice is null)
        {
            Notice = new(NoticeKind.Warning, "地理資料庫未啟用", problem + "匯入與其他欄位不受影響，可到「來源設定」重新選擇。");
        }
    }

    private void OnSettingsToggled()
    {
        RefreshCommands();
        if (Settings.IsOpen)
        {
            _wasOutdated = Settings.IsOutdated;
        }
        else if (Settings.IsOutdated && !_wasOutdated)
        {
            Notice = new(NoticeKind.Information, "可信代理設定已變更", "目前的結果仍採用匯入時的設定，重新匯入後才會套用新設定。");
        }
    }

    private string KeptText => _explorer is null ? "" : "目前顯示上次的結果。";

    private void GoBack()
    {
        _preparation?.Cancel();
        Phase = RestingPhase;
    }

    private void Cancel()
    {
        if (_phase == ShellPhase.Preparing)
        {
            _prepareCancellation?.Cancel();
            return;
        }

        Phase = ShellPhase.Canceling;
        _importCancellation?.Cancel();
    }

    private void SetSelecting(bool value)
    {
        _isSelecting = value;
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        Raise(nameof(CanOpen));
        OpenFilesCommand.Refresh();
        OpenFolderCommand.Refresh();
        StartImportCommand.Refresh();
        BackCommand.Refresh();
        CancelImportCommand.Refresh();
        RetryImportCommand.Refresh();
        Settings.Refresh();
    }
}
