using System.Text.Json;
using Clio.Application;
using Clio.Application.Tests;
using Clio.Export;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>005D：由實際檔案匯入，從匯出畫面的狀態走到寫出的檔案。</summary>
public sealed class ExportFlowTests : ImportFixture
{
    private readonly FakePicker _picker = new();
    private readonly FakeExportPicker _target = new();
    private GatedExport _queries = null!;
    private ShellViewModel _shell = null!;

    private ExplorerViewModel Explorer => _shell.Explorer!;

    private ExportViewModel Export => _shell.Export!;

    private string Output => Path.Combine(Root, "out");

    private string To(string name) => Path.Combine(Output, name);

    private async Task ImportAsync(params IReadOnlyList<string> paths)
    {
        if (_shell is null)
        {
            Directory.CreateDirectory(Output);
            _queries = new(Store);
            _shell = new(_picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules, Store,
                exports: new(_queries, new ExportService(_queries), _target, [Sessions]));
        }

        _picker.Next = paths;
        _shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => _shell.Phase == ShellPhase.Prepared);
        _shell.StartImportCommand.Execute();
        await UiThread.Until(() => _shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
    }

    private async Task OpenAsync()
    {
        Explorer.ExportCommand.Execute();
        await PreviewedAsync();
    }

    private Task PreviewedAsync() => UiThread.Until(() => Export.Preview.IsReady);

    private ExportFieldOption Field(string name) => Export.BasicFields.Concat(Export.SourceFields).Single(f => f.Name == name);

    /// <summary>確認敏感欄後匯出，並等待結果。</summary>
    private async Task ExportAsync(string path, bool canOverwrite = false)
    {
        _target.Next = new(path, canOverwrite);
        Export.IsConfirmed = true;
        Export.ExportCommand.Execute();
        await UiThread.Until(() => Export.HasResult);
    }

    private void AssertNoTemporaryFiles() => Assert.Empty(Directory.GetFiles(Output, "*.tmp"));

    [Fact]
    public Task D1_scope_columns_and_preview_match_the_written_file() => UiThread.Run(async () =>
    {
        await ImportAsync([.. SampleT.Write(Logs)]);
        Explorer.Tab = ExplorerTab.Analysis;
        Assert.False(Explorer.ExportCommand.CanExecute());
        Explorer.Analysis!.OnlyServerErrorsCommand.Execute();
        Explorer.Tab = ExplorerTab.Requests;
        await UiThread.Until(() => !Explorer.IsLoading);
        await OpenAsync();

        Assert.Equal(["來源：全部來源", "時段：不限時間", "URL：不限", "狀態：5xx"], Export.ScopeLines.Select(l => l.ToString()));
        Assert.Equal($"符合 {Explorer.RequestCount} 筆", Export.MatchText);
        Assert.Equal(Explorer.Requests.Select(r => r.Line), Export.PreviewRows.Select(r => r.Cells[Export.PreviewColumns.ToList().IndexOf("line_number")]));
        Assert.True(Export.BasicFields.All(f => f.IsSelected));
        Assert.DoesNotContain(Export.SourceFields, f => f.IsSelected);
        Assert.Contains("peer_ip", Export.SourceFields.Select(f => f.Name));

        Export.FormatIndex = 2;
        await ExportAsync(To("out.json"));
        Assert.Equal(("匯出完成", $"已寫入 {Explorer.RequestCount} 筆。"), (Export.Result!.Title, Export.Result.Message));
        Assert.Equal([To("out.json")], Export.Result.Details);
        Assert.Equal(["clio-requests.json"], _target.Suggested);

        // 檔案與預覽的欄名、順序及內容一致。
        using var document = JsonDocument.Parse(File.ReadAllText(To("out.json")));
        var rows = document.RootElement.EnumerateArray().ToList();
        Assert.Equal(Export.PreviewColumns, rows[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            Export.PreviewRows.Select(r => string.Join("|", r.Cells)),
            rows.Select(r => string.Join("|", r.EnumerateObject().Select(p => p.Value.ValueKind == JsonValueKind.Null ? ExportPreviewRow.Missing : p.Value.ToString()))));
        AssertNoTemporaryFiles();
    });

    [Fact]
    public Task D1_issues_use_only_the_sources_and_keep_their_own_columns() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        Explorer.Analysis!.OnlyServerErrorsCommand.Execute();
        Explorer.Tab = ExplorerTab.Issues;
        await UiThread.Until(() => !Explorer.IsLoading);
        await OpenAsync();
        Assert.True(Export.IsIssues);
        Assert.Equal(["來源"], Export.ScopeLines.Select(l => l.Name));
        Assert.Equal("符合 3 筆", Export.MatchText);
        Assert.Equal(["issue_kind", "issue_field"], Export.BasicFields.TakeLast(2).Select(f => f.Name));
        Assert.Empty(Export.SourceFields);
        await ExportAsync(To("issues.csv"));
        Assert.Equal(4, File.ReadAllLines(To("issues.csv")).Length);
        Assert.Equal(["clio-issues.csv"], _target.Suggested);

        // 切換資料集後套用請求的條件，確認須重新勾選。
        Export.DatasetIndex = 0;
        Assert.Equal((false, false), (Export.IsConfirmed, Export.HasResult));
        await PreviewedAsync();
        Assert.Equal(4, Export.ScopeLines.Count);
        Assert.Equal($"符合 {Explorer.RequestCount} 筆", Export.MatchText);
    });

    [Fact]
    public Task D1_empty_selection_exports_only_the_header() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        Explorer.Selection.Root.ToggleCommand.Execute();
        await OpenAsync();
        Assert.Equal(("符合 0 筆", false), (Export.MatchText, Export.HasPreviewRows));
        Assert.StartsWith("沒有符合的資料", Export.PreviewText);
        await ExportAsync(To("empty.csv"));
        Assert.Single(File.ReadAllLines(To("empty.csv")));
    });

    [Fact]
    public Task D2_sensitive_columns_need_confirmation_again_after_adding_one() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        await OpenAsync();
        Assert.Equal("所選欄位可能含個資：檔名、URL 路徑。", Export.SensitiveText);
        Assert.False(Export.ExportCommand.CanExecute());
        Export.IsConfirmed = true;
        Assert.True(Export.ExportCommand.CanExecute());

        Field("status").IsSelected = false;
        Assert.True(Export.IsConfirmed);
        Field("peer_ip").IsSelected = true;
        Assert.False(Export.ExportCommand.CanExecute());
        Assert.Contains("完整 IP（不會匿名化）", Export.SensitiveText);

        foreach (var field in Export.BasicFields.Concat(Export.SourceFields).Where(f => f.Name != "line_number"))
        {
            field.IsSelected = false;
        }

        Assert.Equal((false, true), (Export.HasSensitiveFields, Export.ExportCommand.CanExecute()));
        await PreviewedAsync();
        Assert.Equal(["line_number"], Export.PreviewColumns);
        Field("line_number").IsSelected = false;
        Assert.Equal((true, false, PanelState.Idle), (Export.HasNoFields, Export.ExportCommand.CanExecute(), Export.Preview.State));
    });

    [Fact]
    public Task D2_late_preview_never_replaces_a_newer_choice() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        var gates = new List<(ExportRequest Request, TaskCompletionSource Gate)>();
        _queries.BeforeReply = request =>
        {
            gates.Add((request, new(TaskCreationOptions.RunContinuationsAsynchronously)));
            return gates[^1].Gate.Task;
        };
        Explorer.ExportCommand.Execute();
        Export.DatasetIndex = 1;
        Field("host").IsSelected = false;
        await UiThread.Until(() => gates.Count == 3);
        Assert.Equal("符合筆數尚未完成", Export.MatchText);

        // 由新到舊回應，較早的兩次都要捨棄。
        foreach (var (_, gate) in gates.OrderBy(g => g.Request.Scope is ExportScope.RequestScope ? 2 : g.Request.Columns.Any(c => c.Name == "host") ? 1 : 0))
        {
            gate.SetResult();
            await PreviewedAsync();
            await Task.Delay(50);
            Assert.Equal("符合 3 筆", Export.MatchText);
            Assert.Equal(["source_id", "environment", "site", "file_name", "line_number", "issue_kind", "issue_field"], Export.PreviewColumns);
            Assert.All(Export.PreviewRows, r => Assert.Equal(7, r.Cells.Count));
        }
    });

    [Fact]
    public Task D2_destination_must_be_allowed_and_confirmed() => UiThread.Run(async () =>
    {
        var logs = WriteSamples();
        await ImportAsync(logs);
        var before = File.ReadAllText(logs[0]);
        File.WriteAllText(To("old.csv"), "原有內容");
        await OpenAsync();

        foreach (var path in new[] { logs[0], Path.Combine(Sessions, "x.csv") })
        {
            await ExportAsync(path, canOverwrite: true);
            Assert.Equal((NoticeKind.Error, false), (Export.Result!.Kind, Export.Result.CanRetry));
            Assert.Contains("不能覆寫", Export.Result.Message);
            Export.FormatIndex ^= 1;
            Assert.False(Export.HasResult);
        }

        Assert.Equal(before, File.ReadAllText(logs[0]));
        Export.FormatIndex = 0;

        await ExportAsync(To("old.csv"));
        Assert.Contains("同名檔案", Export.Result!.Message);
        Assert.False(Export.RetryCommand.CanExecute());
        Assert.Equal("原有內容", File.ReadAllText(To("old.csv")));

        // 使用者關閉選檔視窗時維持原狀。
        _target.Next = null;
        Export.FormatIndex = 1;
        Export.ExportCommand.Execute();
        Assert.Equal((false, false), (Export.HasResult, Export.IsBusy));
        Export.FormatIndex = 0;

        await ExportAsync(To("old.csv"), canOverwrite: true);
        Assert.Equal("匯出完成", Export.Result!.Title);
        Assert.NotEqual("原有內容", File.ReadAllText(To("old.csv")));
    });

    [Fact]
    public Task D3_cancel_keeps_the_file_and_retry_completes() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        File.WriteAllText(To("out.csv"), "原有內容");
        await OpenAsync();
        var reading = new TaskCompletionSource();
        _queries.BeforeBatch = token =>
        {
            reading.TrySetResult();
            return Task.Delay(Timeout.Infinite, token);
        };
        _target.Next = new(To("out.csv"), true);
        Export.IsConfirmed = true;
        Export.ExportCommand.Execute();
        await reading.Task;
        Assert.Equal((true, "正在匯出 out.csv"), (Export.IsBusy, Export.BusyTitle));
        Assert.Single(Directory.GetFiles(Output, "*.tmp"));

        // 匯出中不能返回、開檔或開啟設定。
        Assert.False(Export.CloseCommand.CanExecute() || Export.ExportCommand.CanExecute() || _shell.CanOpen);
        await _shell.DropAsync([Logs]);
        Assert.Equal(ShellPhase.Results, _shell.Phase);

        Export.CancelCommand.Execute();
        Assert.Equal(("正在取消匯出", false), (Export.BusyTitle, Export.CancelCommand.CanExecute()));
        await UiThread.Until(() => !Export.IsBusy);
        Assert.Equal(("匯出已取消", true), (Export.Result!.Title, Export.Result.CanRetry));
        Assert.Equal("原有內容", File.ReadAllText(To("out.csv")));
        AssertNoTemporaryFiles();

        _queries.BeforeBatch = null;
        Export.RetryCommand.Execute();
        await UiThread.Until(() => !Export.IsBusy);
        Assert.Equal("匯出完成", Export.Result!.Title);
        Assert.Equal(5, File.ReadAllLines(To("out.csv")).Length);

        Export.CloseCommand.Execute();
        Assert.Equal((false, true), (_shell.IsExportOpen, _shell.CanOpen));
    });

    [Fact]
    public Task D3_failures_explain_the_next_step() => UiThread.Run(async () =>
    {
        await ImportAsync(Write("long.log", Log("cs-uri-stem sc-status", $"/{new string('a', 32_767)} 200")));
        await OpenAsync();
        Export.FormatIndex = 1;
        await ExportAsync(To("out.xlsx"));
        Assert.Contains("請改用 CSV 或 JSON", Export.Result!.Message);
        Assert.False(Export.Result.CanRetry);
        Assert.Empty(Directory.GetFiles(Output));

        Export.FormatIndex = 0;
        await ExportAsync(Path.Combine(Output, "later", "out.csv"));
        Assert.Contains("找不到目的資料夾", Export.Result!.Message);
        Directory.CreateDirectory(Path.Combine(Output, "later"));
        Export.RetryCommand.Execute();
        await UiThread.Until(() => Export is { IsBusy: false, HasResult: true });
        Assert.Equal("匯出完成", Export.Result!.Title);

        _queries.BeforeReply = _ => throw new StorageException(ImportFailureReason.StorageFailure, "");
        Field("host").IsSelected = false;
        await UiThread.Until(() => Export.Preview.CanRetry);
        Assert.Equal("無法取得預覽，請重試。", Export.PreviewText);
        _queries.BeforeReply = null;
        Export.RetryPreviewCommand.Execute();
        await PreviewedAsync();
        Assert.Equal("符合 1 筆", Export.MatchText);
    });

    [Fact]
    public Task D3_closing_during_an_export_cleans_up_first() => UiThread.Run(async () =>
    {
        await ImportAsync(WriteSamples());
        await OpenAsync();
        var reading = new TaskCompletionSource();
        _queries.BeforeBatch = token =>
        {
            reading.TrySetResult();
            return Task.Delay(Timeout.Infinite, token);
        };
        _target.Next = new(To("out.csv"), false);
        Export.IsConfirmed = true;
        Export.ExportCommand.Execute();
        await reading.Task;

        Assert.Empty(await _shell.ShutDownAsync());
        Assert.Empty(Directory.GetFiles(Output));
        Assert.Empty(Directory.GetDirectories(Sessions));
    });
}
