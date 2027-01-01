using Clio.Application;

namespace Clio.Presentation;

public enum ShellPhase
{
    /// <summary>尚無結果，顯示拖放區。</summary>
    Empty,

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
public sealed record Notice(NoticeKind Kind, string Title, string Message, bool CanRetry = false);

/// <summary>選擇檔案或資料夾。實作只負責對話框。</summary>
public interface ISourcePicker
{
    /// <summary>使用者取消時傳回空清單。</summary>
    Task<IReadOnlyList<string>> PickFilesAsync();

    /// <inheritdoc cref="PickFilesAsync"/>
    Task<IReadOnlyList<string>> PickFolderAsync();
}

public sealed record SkippedItem(string Name, string Reason);

/// <summary>確認畫面的內容。</summary>
public sealed class PreparationViewModel(SourcePreparation preparation, bool replacesResults)
{
    internal IReadOnlyList<LogSource> Sources { get; } = preparation.Sources;

    public string Title { get; } = $"準備匯入 {preparation.Sources.Count} 個檔案";

    public IReadOnlyList<string> Files { get; } = [.. preparation.Sources.Select(s => s.DisplayName)];

    public IReadOnlyList<SkippedItem> Skipped { get; } =
        [.. preparation.Skipped.Select(s => new SkippedItem(s.DisplayName, DisplayText.Skip(s.Reason)))];

    public bool HasSkipped => Skipped.Count > 0;

    public string SkippedTitle => $"略過 {Skipped.Count} 個項目";

    public bool ReplacesResults { get; } = replacesResults;
}

/// <summary>主視窗的狀態。同一時間最多一個匯入工作。</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly ISourcePicker _picker;
    private readonly ISourcePreparer _preparer;
    private readonly IImportService _importer;
    private readonly ILogQueryService _queries;
    private readonly TimeZoneInfo _zone;

    private bool _isSelecting;
    private CancellationTokenSource? _importCancellation;
    private IReadOnlyList<LogSource> _lastSources = [];
    private ShellPhase _phase;
    private Notice? _notice;
    private PreparationViewModel? _preparation;
    private ImportProgress _progress = new("", 0, 0, 0, 0);
    private ExplorerViewModel? _explorer;

    public ShellViewModel(
        ISourcePicker picker, ISourcePreparer preparer, IImportService importer, ILogQueryService queries, TimeZoneInfo? zone = null)
    {
        _picker = picker;
        _preparer = preparer;
        _importer = importer;
        _queries = queries;
        _zone = zone ?? TimeZoneInfo.Local;

        OpenFilesCommand = new(() => _ = SelectAsync(_picker.PickFilesAsync), () => CanOpen);
        OpenFolderCommand = new(() => _ = SelectAsync(_picker.PickFolderAsync), () => CanOpen);
        StartImportCommand = new(() => _ = ImportAsync(_preparation!.Sources), () => _phase == ShellPhase.Prepared && CanOpen);
        BackCommand = new(() => Phase = RestingPhase, () => _phase == ShellPhase.Prepared);
        CancelImportCommand = new(CancelImport, () => _phase == ShellPhase.Importing);
        RetryImportCommand = new(() => _ = ImportAsync(_lastSources), () => CanOpen && _notice is { CanRetry: true });
        DismissNoticeCommand = new(() => Notice = null);
    }

    public ShellPhase Phase
    {
        get => _phase;
        private set
        {
            if (Set(ref _phase, value))
            {
                Raise(nameof(IsEmpty), nameof(IsPrepared), nameof(IsBusy), nameof(IsResults), nameof(BusyTitle));
                RefreshCommands();
            }
        }
    }

    public bool IsEmpty => _phase == ShellPhase.Empty;

    public bool IsPrepared => _phase == ShellPhase.Prepared;

    /// <summary>匯入中或取消中。</summary>
    public bool IsBusy => _phase is ShellPhase.Importing or ShellPhase.Canceling;

    public bool IsResults => _phase == ShellPhase.Results;

    /// <summary>可以開檔或接受拖放。</summary>
    public bool CanOpen => !_isSelecting && !IsBusy;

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
        : _progress.CurrentFile.Length == 0 ? "正在匯入" : $"正在匯入 {_progress.CurrentFile}";

    public string ProgressText =>
        $"已完成 {_progress.CompletedFiles} / {_progress.TotalFiles} 個檔案，已處理 {DisplayText.Grouped(_progress.RequestCount)} 筆請求、{DisplayText.Grouped(_progress.IssueCount)} 筆解析問題";

    /// <summary>上一次成功的結果。匯入、取消與失敗都不會清除。</summary>
    public ExplorerViewModel? Explorer { get => _explorer; private set => Set(ref _explorer, value); }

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
        try
        {
            var paths = await pick();
            if (paths.Count == 0)
            {
                return;
            }

            var preparation = await _preparer.PrepareAsync(paths, CancellationToken.None);
            if (preparation.Sources.Count == 0)
            {
                var reasons = string.Join("、", preparation.Skipped.Take(3).Select(s => $"{s.DisplayName}（{DisplayText.Skip(s.Reason)}）"))
                    + (preparation.Skipped.Count > 3 ? $"等 {preparation.Skipped.Count} 個項目" : "");
                Notice = new(NoticeKind.Warning, "沒有可匯入的檔案",
                    reasons.Length == 0 ? "請選擇 .log 檔案，或包含 .log 檔案的資料夾。" : $"已略過 {reasons}。");
                return;
            }

            Notice = null;
            Preparation = new(preparation, _explorer is not null);
            Phase = ShellPhase.Prepared;
        }
        catch (Exception)
        {
            Notice = new(NoticeKind.Error, "無法準備檔案", "請重新選擇檔案或資料夾。");
        }
        finally
        {
            SetSelecting(false);
        }
    }

    private async Task ImportAsync(IReadOnlyList<LogSource> sources)
    {
        using var cancellation = new CancellationTokenSource();
        _importCancellation = cancellation;
        _lastSources = sources;
        Notice = null;
        Progress = new("", 0, sources.Count, 0, 0);
        Phase = ShellPhase.Importing;

        ImportOutcome outcome;
        try
        {
            var progress = new ContextProgress(value =>
            {
                // 結束後才送達的進度不屬於目前的工作。
                if (_importCancellation == cancellation)
                {
                    Progress = value;
                }
            });
            outcome = await _importer.ImportAsync(sources, progress, cancellation.Token);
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
        switch (outcome)
        {
            case ImportOutcome.Completed completed:
                _explorer?.Deactivate();
                Explorer = new(_queries, completed.Session, _zone);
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
    }

    private string KeptText => _explorer is null ? "" : "目前顯示上次的結果。";

    private void CancelImport()
    {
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
    }

    /// <summary>有 UI 執行緒時轉回該執行緒，否則直接呼叫。</summary>
    private sealed class ContextProgress(Action<ImportProgress> handler) : IProgress<ImportProgress>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current;

        public void Report(ImportProgress value)
        {
            if (_context is null)
            {
                handler(value);
            }
            else
            {
                _context.Post(_ => handler(value), null);
            }
        }
    }
}
