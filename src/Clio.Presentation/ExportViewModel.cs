using Clio.Application;

namespace Clio.Presentation;

/// <summary>使用者選擇的目的檔。</summary>
/// <param name="Path">完整路徑。</param>
/// <param name="CanOverwrite">檔案已存在，且使用者已確認取代。</param>
public sealed record ExportTarget(string Path, bool CanOverwrite);

/// <summary>選擇目的檔。實作負責在檔案已存在時請使用者確認取代。</summary>
public interface IExportPicker
{
    /// <summary>使用者取消時傳回 <see langword="null"/>。</summary>
    Task<ExportTarget?> PickAsync(string suggestedName, ExportFormat format);
}

/// <summary>匯出所需的服務。</summary>
/// <param name="Queries">預覽。</param>
/// <param name="Service">寫出檔案。</param>
/// <param name="Picker">選擇目的檔。</param>
/// <param name="ProtectedPaths">不可覆寫的程式資料，包含工作階段暫存。輸入檔由主視窗另外加入。</param>
public sealed record ExportServices(
    IExportQueryService Queries, IExportService Service, IExportPicker Picker, IReadOnlyList<string> ProtectedPaths);

/// <summary>開啟匯出當下的範圍。</summary>
internal sealed record ExportContext(
    ExportScope Requests, IReadOnlyList<FieldLine> RequestLines, ExportScope Issues, IReadOnlyList<FieldLine> IssueLines, bool IsIssues);

/// <summary>一個可勾選的欄位。</summary>
public sealed class ExportFieldOption : ObservableObject
{
    private readonly Action<ExportFieldOption> _changed;
    private bool _isSelected;

    internal ExportFieldOption(ExportColumn column, Action<ExportFieldOption> changed) =>
        (Column, _isSelected, _changed) = (column, column.IsDefault, changed);

    internal ExportColumn Column { get; }

    public string Label => ExportText.Label(Column.Field);

    /// <summary>檔案中的欄名。</summary>
    public string Name => Column.Name;

    public string AccessibleName => $"{Label}，{Name}" + (Column.Sensitivity == ExportSensitivity.None ? "" : "，可能含個資");

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                _changed(this);
            }
        }
    }

    public override string ToString() => AccessibleName;
}

/// <summary>預覽的一列，值的順序與欄名相同。</summary>
public sealed class ExportPreviewRow
{
    /// <summary>檔案中留空或為 null，與空字串不同。</summary>
    public const string Missing = "（缺值）";

    internal ExportPreviewRow(IReadOnlyList<string> columns, ExportRow row)
    {
        Cells = Array.AsReadOnly([.. row.Values.Select(v => v.ToText() ?? Missing)]);
        AccessibleName = string.Join("，", columns.Zip(Cells, (name, value) => $"{name} {value}"));
    }

    public IReadOnlyList<string> Cells { get; }

    public string AccessibleName { get; }

    public override string ToString() => AccessibleName;
}

/// <summary>
/// 匯出畫面。範圍在開啟時固定，改變資料集或欄位會重新預覽並捨棄較早的回應。同一時間最多一個匯出工作。
/// </summary>
public sealed class ExportViewModel : ObservableObject
{
    public const int PreviewRowCount = 10;

    private static readonly ExportFormat[] Formats = [ExportFormat.Csv, ExportFormat.Xlsx, ExportFormat.Json];

    private readonly ExportServices _services;
    private readonly ExportContext _context;
    private readonly IReadOnlyList<string> _protectedPaths;
    private readonly IReadOnlyList<ExportFieldOption> _requestFields;
    private readonly IReadOnlyList<ExportFieldOption> _issueFields;

    private bool _isIssues;
    private int _formatIndex;
    private bool _isConfirmed;
    private bool _isPicking;
    private bool _isBusy;
    private bool _isCanceling;
    private string _fileName = "";
    private ExportProgress _progress = new(0, 0);
    private Notice? _result;
    private CancellationTokenSource? _cancellation;
    private Task<ExportOutcome> _work = Task.FromResult<ExportOutcome>(new ExportOutcome.Canceled());
    private (ExportRequest Request, ExportDestination Destination)? _last;

    internal ExportViewModel(ExportServices services, ExportContext context, IReadOnlyList<string> inputs, Action close)
    {
        _services = services;
        _context = context;
        _protectedPaths = [.. inputs, .. services.ProtectedPaths];
        _isIssues = context.IsIssues;
        _requestFields = [.. context.Requests.AvailableColumns.Select(c => new ExportFieldOption(c, OnFieldChanged))];
        _issueFields = [.. context.Issues.AvailableColumns.Select(c => new ExportFieldOption(c, OnFieldChanged))];
        Preview = new("預覽", OnPreviewChanged);
        ExportCommand = new(() => _ = PickAndExportAsync(), () => CanExport);
        RetryCommand = new(() => _ = RunAsync(_last!.Value.Request, _last.Value.Destination), () => CanExport && _result is { CanRetry: true });
        CancelCommand = new(Cancel, () => _isBusy && !_isCanceling);
        RetryPreviewCommand = new(LoadPreview, () => Preview.CanRetry);
        CloseCommand = new(() =>
        {
            Preview.Reset();
            close();
        }, () => !_isBusy && !_isPicking);
        LoadPreview();
    }

    public IReadOnlyList<string> DatasetOptions { get; } = ["請求", "解析問題"];

    public int DatasetIndex
    {
        get => _isIssues ? 1 : 0;
        set
        {
            if (value >= 0 && Set(ref _isIssues, value == 1))
            {
                Raise(nameof(IsIssues), nameof(ScopeLines), nameof(BasicFields), nameof(SourceFields), nameof(HasSourceFields));
                IsConfirmed = false;
                OnSelectionChanged();
            }
        }
    }

    public bool IsIssues => _isIssues;

    /// <summary>資料集套用的範圍。解析問題只有來源，不適用的條件由畫面說明。</summary>
    public IReadOnlyList<FieldLine> ScopeLines => _isIssues ? _context.IssueLines : _context.RequestLines;

    public IReadOnlyList<string> FormatOptions { get; } = ["CSV", "Excel（XLSX）", "JSON"];

    public int FormatIndex
    {
        get => _formatIndex;
        set
        {
            if (value >= 0 && Set(ref _formatIndex, value))
            {
                Raise(nameof(FormatNote));
                Result = null;
            }
        }
    }

    public string FormatNote => ExportText.Format(Format);

    /// <summary>預設輸出的欄位。</summary>
    public IReadOnlyList<ExportFieldOption> BasicFields => [.. Fields.Where(f => f.Column.IsDefault)];

    /// <summary>IP 與來源衍生資訊，預設不選。</summary>
    public IReadOnlyList<ExportFieldOption> SourceFields => [.. Fields.Where(f => !f.Column.IsDefault)];

    public bool HasSourceFields => !_isIssues;

    public bool HasNoFields => !Selected.Any();

    public bool HasSensitiveFields => Selected.Any(IsSensitive);

    public string SensitiveText => HasSensitiveFields
        ? $"所選欄位可能含個資：{string.Join("、", Selected.Where(IsSensitive).Select(f => ExportText.Sensitive(f.Column.Sensitivity)).Distinct())}。"
        : "";

    /// <summary>使用者確認輸出可能含個資的欄位。加入新的這類欄位後須重新確認。</summary>
    public bool IsConfirmed
    {
        get => _isConfirmed;
        set
        {
            if (Set(ref _isConfirmed, value))
            {
                Raise(nameof(NeedsConfirmation));
                RefreshCommands();
            }
        }
    }

    /// <summary>只差確認就能匯出。</summary>
    public bool NeedsConfirmation => HasSensitiveFields && !_isConfirmed;

    public AnalysisPanel<ExportPreview> Preview { get; }

    /// <summary>與 <see cref="PreviewRows"/> 對應的欄名。</summary>
    public IReadOnlyList<string> PreviewColumns { get; private set; } = [];

    public IReadOnlyList<ExportPreviewRow> PreviewRows { get; private set; } = [];

    public bool HasPreviewRows => PreviewRows.Count > 0;

    public string PreviewText => HasNoFields ? "選取欄位後才會顯示預覽。"
        : Preview.Value is not { } preview ? Preview.Message
        : preview.MatchCount == 0 ? "沒有符合的資料。仍可匯出只有欄名的檔案，JSON 則為空陣列。"
        : $"前 {preview.Rows.Count} 筆，實際會匯出全部 {DisplayText.Grouped(preview.MatchCount)} 筆。";

    public string MatchText => Preview.Value is { } preview ? $"符合 {DisplayText.Grouped(preview.MatchCount)} 筆" : "符合筆數尚未完成";

    /// <summary>匯出中或取消中。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                Raise(nameof(IsEditing));
                RefreshCommands();
            }
        }
    }

    public bool IsEditing => !_isBusy;

    public string BusyTitle => _isCanceling ? "正在取消匯出" : $"正在匯出 {_fileName}";

    public ExportProgress Progress
    {
        get => _progress;
        private set
        {
            if (Set(ref _progress, value))
            {
                Raise(nameof(ProgressText));
            }
        }
    }

    public string ProgressText => $"已寫入 {DisplayText.Grouped(_progress.WrittenRows)} / {DisplayText.Grouped(_progress.TotalRows)} 筆";

    /// <summary>上一次匯出的結果。改變任何選項後清除。</summary>
    public Notice? Result
    {
        get => _result;
        private set
        {
            if (Set(ref _result, value))
            {
                Raise(nameof(HasResult), nameof(ResultName));
                RefreshCommands();
            }
        }
    }

    public bool HasResult => _result is not null;

    public string ResultName => _result is { } result
        ? string.Join("，", [result.Title, result.Message, .. result.Details ?? []])
        : "";

    public RelayCommand ExportCommand { get; }

    /// <summary>以相同的要求與位置再試一次。</summary>
    public RelayCommand RetryCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand RetryPreviewCommand { get; }

    public RelayCommand CloseCommand { get; }

    private ExportFormat Format => Formats[_formatIndex];

    private IReadOnlyList<ExportFieldOption> Fields => _isIssues ? _issueFields : _requestFields;

    private IEnumerable<ExportFieldOption> Selected => Fields.Where(f => f.IsSelected);

    private bool CanExport => !_isBusy && !_isPicking && !HasNoFields && !NeedsConfirmation;

    /// <summary>取消匯出並等待檔案清理，不需要 UI 執行緒。</summary>
    internal async Task<string?> StopAsync()
    {
        Preview.Reset();
        _cancellation?.Cancel();
        try
        {
            return (await _work.ConfigureAwait(false)).LeftoverPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool IsSensitive(ExportFieldOption field) => field.Column.Sensitivity != ExportSensitivity.None;

    private ExportRequest? CreateRequest() => ExportRequest.TryCreate(
        _isIssues ? _context.Issues : _context.Requests, Selected.Select(f => f.Column.Field), Format, out var request, out _)
        ? request
        : null;

    private void OnFieldChanged(ExportFieldOption field)
    {
        if (field.IsSelected && IsSensitive(field))
        {
            IsConfirmed = false;
        }

        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        Result = null;
        Raise(nameof(HasNoFields), nameof(HasSensitiveFields), nameof(SensitiveText), nameof(NeedsConfirmation));
        RefreshCommands();
        LoadPreview();
    }

    private void LoadPreview()
    {
        if (CreateRequest() is { } request)
        {
            _ = Preview.StartAsync(token => _services.Queries.GetPreviewAsync(request, PreviewRowCount, token));
        }
        else
        {
            Preview.Reset();
        }
    }

    private void OnPreviewChanged()
    {
        PreviewColumns = [.. Selected.Select(f => f.Name)];
        PreviewRows = Preview.Value is { } preview ? [.. preview.Rows.Select(r => new ExportPreviewRow(PreviewColumns, r))] : [];
        Raise(nameof(PreviewColumns), nameof(PreviewRows), nameof(HasPreviewRows), nameof(PreviewText), nameof(MatchText));
        RetryPreviewCommand.Refresh();
    }

    private async Task PickAndExportAsync()
    {
        var request = CreateRequest()!;
        ExportTarget? target = null;
        SetPicking(true);
        try
        {
            var extension = request.Format.ToString().ToLowerInvariant();
            target = await _services.Picker.PickAsync($"clio-{(_isIssues ? "issues" : "requests")}.{extension}", request.Format);
        }
        catch (Exception)
        {
            Result = new(NoticeKind.Error, "無法選擇位置", "請再試一次。");
        }
        finally
        {
            SetPicking(false);
        }

        if (target is null)
        {
            return;
        }

        if (ExportDestination.TryCreate(target.Path, target.CanOverwrite, _protectedPaths, out var destination, out var error))
        {
            await RunAsync(request, destination);
        }
        else
        {
            Result = new(NoticeKind.Error, "不能匯出到這個位置",
                error == ExportDestinationError.Protected ? ExportText.Protected : "檔名或路徑無效，請重新選擇位置。");
        }
    }

    private async Task RunAsync(ExportRequest request, ExportDestination destination)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _last = (request, destination);
        _fileName = Path.GetFileName(destination.FullPath);
        _isCanceling = false;
        Result = null;
        Progress = new(0, Preview.Value?.MatchCount ?? 0);
        Raise(nameof(BusyTitle));
        IsBusy = true;

        ExportOutcome? outcome = null;
        try
        {
            var progress = new ContextProgress<ExportProgress>(value =>
            {
                // 結束後才送達的進度不屬於目前的工作。
                if (_cancellation == cancellation)
                {
                    Progress = value;
                }
            });
            _work = _services.Service.ExportAsync(request, destination, progress, cancellation.Token);
            outcome = await _work;
        }
        catch (Exception)
        {
            // 例外訊息可能含路徑，畫面只提供重試。
        }

        _cancellation = null;
        Result = Describe(outcome, destination);
        IsBusy = false;
    }

    private static Notice Describe(ExportOutcome? outcome, ExportDestination destination)
    {
        const string unchanged = "目的檔沒有變動。";
        var notice = outcome switch
        {
            ExportOutcome.Completed completed => new Notice(
                NoticeKind.Information, "匯出完成", $"已寫入 {DisplayText.Grouped(completed.Rows)} 筆。", Details: [destination.FullPath]),
            ExportOutcome.Canceled => new(NoticeKind.Information, "匯出已取消", unchanged, CanRetry: true),
            ExportOutcome.Failed failed => new(
                NoticeKind.Error, "匯出失敗", ExportText.Failure(failed.Reason) + unchanged, ExportText.CanRetry(failed.Reason)),
            _ => new(NoticeKind.Error, "匯出失敗", "發生未預期的錯誤，請重試。", CanRetry: true),
        };
        return outcome?.LeftoverPath is { } leftover
            ? notice with { Message = notice.Message + "以下暫存檔無法刪除，請自行刪除。", Details = [leftover] }
            : notice;
    }

    private void Cancel()
    {
        _isCanceling = true;
        Raise(nameof(BusyTitle));
        CancelCommand.Refresh();
        _cancellation?.Cancel();
    }

    private void SetPicking(bool value)
    {
        _isPicking = value;
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        ExportCommand.Refresh();
        RetryCommand.Refresh();
        CancelCommand.Refresh();
        CloseCommand.Refresh();
    }
}
