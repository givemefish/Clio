using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Clio.Application;
using Clio.Export;
using Clio.GeoIp;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>
/// 005E：組裝與 Clio.exe 相同的服務，從固定的合成 Log 匯入，經匯出畫面寫出三種格式，再用不依賴產品程式的讀法核對。
/// 預期值全部手寫。
/// </summary>
public sealed class ExportRegressionTests : ImportFixture
{
    private const string Secret = SampleLogs.Secret;
    private const string Chrome = "Mozilla/5.0+(Windows+NT+10.0;+Win64;+x64)+AppleWebKit/537.36+(KHTML,+like+Gecko)+Chrome/143.0.0.0+Safari/537.36";
    private const string Header =
        "#Fields: date time cs-method cs-uri-stem c-ip cs(User-Agent) cs(Referer) X-Forwarded-For cs-uri-query cs(Cookie) cs-username "
        + "sc-status sc-substatus sc-win32-status time-taken sc-bytes cs-bytes";

    /// <summary>第 2、3、6 行為請求，第 4 行欄數不符，第 5 行數值錯誤。檔名與第 3 行的路徑可能被試算表當成公式。</summary>
    private static readonly string Web01 = $"""
        {Header}
        2026-08-01 10:00:02 GET /訂單,"a"😀 10.0.0.2 {Chrome} https://u:{Secret}@ref.example/{Secret}?{Secret} 1.2.3.4 {Secret} {Secret} {Secret} 200 0 0 0 9007199254740993 -
        2026-08-01 10:00:00.1234567 POST =1+1 198.51.100.9 {Secret} - 1.2.3.4 - - - 500 19 64 900 0 10
        {Secret} {Secret}
        2026-08-01 10:00:03 GET /bad 10.0.0.2 - - - {Secret} - - 200 0 0 {Secret} 1 1
        - - - /缺值 - - - - - - - - - - - - -
        """;

    /// <summary>第 2 行與 WEB01 第 3 行同一時刻，來源順序較後。</summary>
    private static readonly string Web02 = $"""
        {Header}
        2026-08-01 10:00:00.1234567 GET /pay 192.168.1.5 - - - - - - 503 0 0 30 200 20
        2026-08-01 10:00:01 GET /pay 192.168.1.5 - - - - - - 200 0 0 12 300 30
        """;

    // 欄位順序與欄名清單相同。# 開頭為數值，NULL 為缺值。
    private const string A2 = "#1|正式|WEB01|商城|=1.log|#2|2026-08-01T10:00:02.0000000Z|GET|/訂單,\"a\"😀|#200|#0|#0|#0|#9007199254740993|NULL"
        + "|10.0.0.2|1.2.3.4|forwarded_chain|NULL|known|Chrome|Windows|desktop|known|https://ref.example";
    private const string A3 = "#1|正式|WEB01|商城|=1.log|#3|2026-08-01T10:00:00.1234567Z|POST|=1+1|#500|#19|#64|#900|#0|#10"
        + "|198.51.100.9|198.51.100.9|direct_peer|NULL|unknown|NULL|NULL|NULL|missing|NULL";
    private const string A6 = "#1|正式|WEB01|商城|=1.log|#6|NULL|NULL|/缺值|NULL|NULL|NULL|NULL|NULL|NULL"
        + "|NULL|NULL|unknown|peer_missing|missing|NULL|NULL|NULL|missing|NULL";
    private const string B2 = "#2|正式|WEB02|商城|2.log|#2|2026-08-01T10:00:00.1234567Z|GET|/pay|#503|#0|#0|#30|#200|#20"
        + "|192.168.1.5|192.168.1.5|direct_peer|NULL|missing|NULL|NULL|NULL|missing|NULL";
    private const string B3 = "#2|正式|WEB02|商城|2.log|#3|2026-08-01T10:00:01.0000000Z|GET|/pay|#200|#0|#0|#12|#300|#30"
        + "|192.168.1.5|192.168.1.5|direct_peer|NULL|missing|NULL|NULL|NULL|missing|NULL";
    private const string RequestColumns = "source_id|environment|host|site|file_name|line_number|time_utc|method|uri_stem|status|sub_status|win32_status"
        + "|time_taken_ms|bytes_sent|bytes_received|peer_ip|source_ip|origin_evidence|origin_unknown_reason|device_state|browser|operating_system"
        + "|device_kind|referer_state|referer_site";

    private readonly FakePicker _picker = new();
    private readonly FakeGeoPicker _geoPicker = new();
    private readonly FakeExportPicker _target = new();
    private GatedExport _queries = null!;
    private ShellViewModel _shell = null!;

    private ExplorerViewModel Explorer => _shell.Explorer!;

    private ExportViewModel Export => _shell.Export!;

    private async Task StartAsync()
    {
        var proxies = new JsonProxySettingsStore(Path.Combine(Root, "settings", "proxy.json"));
        await proxies.SaveAsync(SourceSamples.Proxies, default);
        _queries = new(Store);
        _shell = new(_picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules, Store, proxies,
            new(new MmdbLocator(), new JsonGeoSettingsStore(Path.Combine(Root, "settings", "geoip.json")), _geoPicker),
            new(_queries, new ExportService(_queries), _target, [Sessions]));
    }

    private async Task ImportAsync(params IReadOnlyList<string> paths)
    {
        _picker.Next = paths;
        _shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => _shell.Phase == ShellPhase.Prepared);
        foreach (var (row, i) in _shell.Preparation!.Rows.Select((r, i) => (r, i)))
        {
            (row.Environment, row.Host, row.Site) = ("正式", $"WEB0{i + 1}", "商城");
        }

        _shell.StartImportCommand.Execute();
        await LoadedAsync();
    }

    private Task LoadedAsync() => UiThread.Until(() => _shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });

    private Task ImportSampleAsync() => ImportAsync(Write("=1.log", Web01), Write("2.log", Web02));

    private async Task OpenAsync()
    {
        Explorer.ExportCommand.Execute();
        foreach (var field in Export.SourceFields)
        {
            field.IsSelected = true;
        }

        await UiThread.Until(() => Export.Preview.IsReady);
    }

    /// <summary>依畫面目前的範圍寫出一種格式，傳回檔案路徑。</summary>
    private async Task<string> ExportAsync(ExportFormat format)
    {
        var path = Path.Combine(Root, $"out.{format.ToString().ToLowerInvariant()}");
        Export.FormatIndex = format switch { ExportFormat.Csv => 0, ExportFormat.Xlsx => 1, _ => 2 };
        _target.Next = new(path, true);
        Export.ExportCommand.Execute();
        await UiThread.Until(() => Export is { HasResult: true, IsBusy: false });
        Assert.Equal("匯出完成", Export.Result!.Title);
        return path;
    }

    /// <summary>三種格式與預覽都必須與手寫的列相同，包含順序、欄名與型別。</summary>
    private async Task AssertFilesAsync(string columns, params string[] rows)
    {
        Assert.Equal(columns, string.Join("|", Export.PreviewColumns));
        Assert.Equal(rows.Select(r => r.Replace("#", "")), Export.PreviewRows.Select(r => string.Join("|", r.Cells).Replace(ExportPreviewRow.Missing, "NULL")));
        Assert.Equal($"符合 {rows.Length} 筆", Export.MatchText);

        Assert.Equal([columns, .. rows], ReadJson(await ExportAsync(ExportFormat.Json), columns));

        // 超過 15 位的整數在 XLSX 為文字。
        Assert.Equal([columns, .. rows.Select(r => r.Replace("#9007199254740993", "9007199254740993"))], ReadXlsx(await ExportAsync(ExportFormat.Xlsx)));

        // CSV 沒有型別，可能成為公式的文字前加單引號。
        Assert.Equal([columns, .. rows.Select(r => r.Replace("#", "").Replace("|=", "|'="))], ReadCsv(await ExportAsync(ExportFormat.Csv)));
        Assert.Empty(Directory.GetFiles(Root, "*.tmp"));
    }

    private static List<string> ReadJson(string path, string columns)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        return [columns, .. document.RootElement.EnumerateArray().Select(row =>
        {
            Assert.Equal(columns, string.Join("|", row.EnumerateObject().Select(p => p.Name)));
            return string.Join("|", row.EnumerateObject().Select(p => p.Value.ValueKind switch
            {
                JsonValueKind.Null => "NULL",
                JsonValueKind.Number => "#" + p.Value.GetRawText(),
                _ => p.Value.GetString(),
            }));
        })];
    }

    private static List<string> ReadCsv(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(Encoding.UTF8.Preamble.ToArray(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var (rows, fields, field, quoted, wasQuoted) = (new List<string>(), new List<string>(), new StringBuilder(), false, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append(text[++i]);
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                (quoted, wasQuoted) = (true, true);
            }
            else if (c is ',' or '\r')
            {
                fields.Add(field.Length == 0 && !wasQuoted ? "NULL" : field.ToString());
                field.Clear();
                wasQuoted = false;
                if (c == '\r')
                {
                    Assert.Equal('\n', text[++i]);
                    rows.Add(string.Join("|", fields));
                    fields.Clear();
                }
            }
            else
            {
                field.Append(c);
            }
        }

        Assert.Equal((0, 0, false), (fields.Count, field.Length, quoted));
        return rows;
    }

    private static List<string> ReadXlsx(string path)
    {
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var archive = ZipFile.OpenRead(path);
        using var stream = Assert.Single(archive.Entries, e => e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)).Open();
        var sheet = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        Assert.Empty(sheet.Descendants(main + "f"));
        var rows = sheet.Descendants(main + "row").ToList();
        var width = rows[0].Elements().Count();
        return [.. rows.Select(row =>
        {
            var cells = Enumerable.Repeat("NULL", width).ToArray();
            foreach (var cell in row.Elements(main + "c"))
            {
                var column = cell.Attribute("r")!.Value.TrimEnd([.. "0123456789"]).Aggregate(0, (n, c) => n * 26 + c - 'A' + 1);
                cells[column - 1] = (cell.Attribute("t")?.Value == "inlineStr" ? "" : "#") + cell.Value;
            }

            return string.Join("|", cells);
        })];
    }

    /// <summary>檔案的全部位元組，XLSX 則為解壓後的每個部分。</summary>
    private static string AllText(string path)
    {
        if (Path.GetExtension(path) != ".xlsx")
        {
            return File.ReadAllText(path);
        }

        using var archive = ZipFile.OpenRead(path);
        return string.Concat(archive.Entries.Select(e =>
        {
            using var reader = new StreamReader(e.Open());
            return e.FullName + reader.ReadToEnd();
        }));
    }

    [Fact]
    public Task E1_every_format_matches_the_written_sample_across_sources_and_filters() => UiThread.Run(async () =>
    {
        await StartAsync();
        await ImportSampleAsync();

        // 跨來源依時間排列，同時刻依來源順序，缺時最後。
        await OpenAsync();
        await AssertFilesAsync(RequestColumns, A3, B2, B3, A2, A6);
        Export.CloseCommand.Execute();

        // 狀態條件。
        Explorer.Analysis!.OnlyServerErrorsCommand.Execute();
        await LoadedAsync();
        await OpenAsync();
        await AssertFilesAsync(RequestColumns, A3, B2);
        Export.CloseCommand.Execute();

        // 再加上來源，只留 WEB02。
        Explorer.Selection.Root.Children[0].Children.Single(n => n.Name == "WEB01").ToggleCommand.Execute();
        await LoadedAsync();
        await OpenAsync();
        await AssertFilesAsync(RequestColumns, B2);

        // 解析問題只依來源，不套用狀態條件。
        Export.DatasetIndex = 1;
        await UiThread.Until(() => Export.Preview.IsReady);
        Assert.Equal("符合 0 筆", Export.MatchText);
        Export.CloseCommand.Execute();
        Explorer.Selection.Root.Children[0].Children.Single(n => n.Name == "WEB01").ToggleCommand.Execute();
        Explorer.Tab = ExplorerTab.Issues;
        await LoadedAsync();
        await OpenAsync();
        await AssertFilesAsync("source_id|environment|host|site|file_name|line_number|issue_kind|issue_field",
            "#1|正式|WEB01|商城|=1.log|#4|field_count_mismatch|NULL", "#1|正式|WEB01|商城|=1.log|#5|invalid_number|time-taken");
    });

    [Fact]
    public Task E2_secrets_never_reach_any_file() => UiThread.Run(async () =>
    {
        await StartAsync();
        await ImportAsync(Write("=1.log", Web01), Write("s.log", SampleLogs.Sensitive), Write("source.log", SourceSamples.Log));
        foreach (var tab in new[] { ExplorerTab.Requests, ExplorerTab.Issues })
        {
            Explorer.Tab = tab;
            await LoadedAsync();
            await OpenAsync();
            Assert.All(Export.PreviewRows, r => Assert.DoesNotContain(Secret, r.AccessibleName, StringComparison.OrdinalIgnoreCase));
            foreach (var format in Enum.GetValues<ExportFormat>())
            {
                var text = AllText(await ExportAsync(format));
                Assert.Contains("source.log", text);
                Assert.DoesNotContain(Secret, text, StringComparison.OrdinalIgnoreCase);
            }

            Export.CloseCommand.Execute();
        }
    });

    [Fact]
    public Task E2_all_pages_are_exported_while_the_list_shows_one() => UiThread.Run(async () =>
    {
        const int count = 20_005;
        await StartAsync();
        await ImportAsync(Write("big.log", Log("sc-status cs-uri-stem", Enumerable.Range(2, count).Select(n => $"200 /item/{n}"))));
        Explorer.NextPageCommand.Execute();
        await LoadedAsync();
        Assert.Equal(200, Explorer.Requests.Count);
        await OpenAsync();
        Assert.Equal(("符合 20,005 筆", ExportViewModel.PreviewRowCount), (Export.MatchText, Export.PreviewRows.Count));

        foreach (var format in Enum.GetValues<ExportFormat>())
        {
            var path = await ExportAsync(format);
            var rows = format switch
            {
                ExportFormat.Csv => ReadCsv(path),
                ExportFormat.Json => ReadJson(path, RequestColumns),
                _ => ReadXlsx(path),
            };
            Assert.Equal(Enumerable.Range(2, count).Select(n => ($"{n}", $"/item/{n}")),
                rows.Skip(1).Select(r => r.Split('|')).Select(r => (r[5].TrimStart('#'), r[8])));
        }

        Export.CloseCommand.Execute();
        Assert.Equal("/item/202", Explorer.Requests[0].Path);
    });

    [Fact]
    public Task E3_switching_sessions_drops_late_previews_and_exports_only_the_new_one() => UiThread.Run(async () =>
    {
        await StartAsync();
        await ImportSampleAsync();
        var late = new TaskCompletionSource();
        _queries.BeforeReply = _ => late.Task;
        Explorer.ExportCommand.Execute();
        var old = Export;
        old.CloseCommand.Execute();
        _queries.BeforeReply = null;

        await ImportAsync(Write("2.log", Web02));
        // 新結果顯示後才在背景刪除舊的暫存。
        await UiThread.Until(() => Directory.GetDirectories(Sessions).Length == 1);
        await OpenAsync();
        late.SetResult();
        await Task.Delay(50);
        Assert.False(old.HasPreviewRows);
        await AssertFilesAsync(RequestColumns, [.. new[] { B2, B3 }.Select(r => r.Replace("#2|正式|WEB02", "#1|正式|WEB01"))]);
    });

    [Fact]
    public Task E3_analysis_detail_and_location_are_unchanged_after_exporting() => UiThread.Run(async () =>
    {
        await StartAsync();
        var database = Path.Combine(Root, "a.mmdb");
        File.WriteAllBytes(database, SourceSamples.Database());
        _geoPicker.Next = database;
        _shell.Settings.Geo!.ChooseCommand.Execute();
        await UiThread.Until(() => !_shell.Settings.Geo.IsOpening && _shell.Settings.Geo.ChooseCommand.CanExecute());
        await ImportSampleAsync();

        // 由分析回查，匯出後仍是同一組條件與列。
        Explorer.Tab = ExplorerTab.Analysis;
        await UiThread.Until(() => Explorer.Analysis is { IsLoading: false, Summary.IsReady: true, Groups.Panel.IsReady: true });
        Explorer.Analysis!.OnlyServerErrorsCommand.Execute();
        await UiThread.Until(() => Explorer.Analysis is { IsLoading: false, Summary.IsReady: true, Groups.Panel.IsReady: true });
        Explorer.Analysis.ViewMatchesCommand.Execute();
        await LoadedAsync();
        string Rows() => string.Join(" ", Explorer.Requests.Select(r => $"{r.Source}:{r.Line}"));
        var before = Rows();
        await OpenAsync();
        await AssertFilesAsync(RequestColumns, A3, B2);
        Export.CloseCommand.Execute();
        Assert.Equal(("=1.log:3 2.log:2", before), (before, Rows()));

        // 位置只在明細查詢，不會進入檔案。
        Explorer.ReturnToAnalysisCommand.Execute();
        Assert.Equal(ExplorerTab.Analysis, Explorer.Tab);
        Explorer.Analysis.RemoveStatusCommand.Execute();
        Explorer.Tab = ExplorerTab.Requests;
        await LoadedAsync();
        Explorer.SelectedRequest = Explorer.Requests.Single(r => r is { Source: "=1.log", Line: "2" });
        Explorer.OpenDetailCommand.Execute();
        await UiThread.Until(() => Explorer.Detail!.Content is RequestDetailContent c && c.Source.Any(l => l.Value.Contains("Country A")));
        Assert.All(Enum.GetValues<ExportFormat>(), f => Assert.DoesNotContain("Country", AllText(Path.Combine(Root, $"out.{f.ToString().ToLowerInvariant()}"))));
    });
}
