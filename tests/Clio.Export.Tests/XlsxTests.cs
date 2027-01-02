using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Clio.Application;
using Clio.Storage.Tests;

namespace Clio.Export.Tests;

/// <summary>005C。以 .NET 的 ZIP 與 XML 讀取器檢查檔案結構，再把儲存格讀回。</summary>
public sealed class XlsxTests : ExportFixture
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <param name="Kind">n 為數值，s 為文字。</param>
    private sealed record Cell(string Reference, char Kind, string Value);

    private static XDocument Load(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    /// <summary>經由活頁簿與關聯檔找到各工作表，順序與名稱都來自檔案。</summary>
    private static List<(string Name, string Path)> Sheets(ZipArchive archive)
    {
        var targets = Load(archive, "xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => e.Attribute("Id")!.Value, e => e.Attribute("Target")!.Value);
        return [.. Load(archive, "xl/workbook.xml").Descendants(Main + "sheet")
            .Select(e => (e.Attribute("name")!.Value, "xl/" + targets[e.Attribute(Links + "id")!.Value]))];
    }

    private static List<List<Cell>> Rows(ZipArchive archive, string path) =>
    [
        .. Load(archive, path).Descendants(Main + "row").Select((row, index) =>
        {
            Assert.Equal($"{index + 1}", row.Attribute("r")!.Value);
            return row.Elements(Main + "c").Select(c => c.Attribute("t")?.Value == "inlineStr"
                ? new Cell(c.Attribute("r")!.Value, 's', Unescape(Assert.Single(c.Elements()).Element(Main + "t")!.Value))
                : new Cell(c.Attribute("r")!.Value, 'n', Assert.Single(c.Elements(Main + "v")).Value)).ToList();
        }),
    ];

    private static string Unescape(string text) =>
        Regex.Replace(text, "_x([0-9A-Fa-f]{4})_", m => $"{(char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)}");

    private async Task<List<List<Cell>>> ExportOneAsync(ExportRequest request, long count)
    {
        Assert.Equal(new ExportOutcome.Completed(count), await ExportAsync(request, To(Target, canOverwrite: true)));
        using var archive = ZipFile.OpenRead(Target);
        return Rows(archive, Assert.Single(Sheets(archive)).Path);
    }

    [Fact]
    public async Task C2_package_has_only_the_expected_parts()
    {
        var session = await ImportAsync([Row(1, "=1+1")]);

        await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Xlsx));

        using var archive = ZipFile.OpenRead(Target);
        // 沒有公式、外部連結、共用字串表、巨集或含使用者資訊的文件屬性。
        Assert.Equal(
            ["[Content_Types].xml", "_rels/.rels", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml"],
            archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(("requests", "xl/worksheets/sheet1.xml"), Assert.Single(Sheets(archive)));
        Assert.Equal(
            ["c", "col", "cols", "is", "row", "sheetData", "t", "v", "worksheet"],
            Load(archive, "xl/worksheets/sheet1.xml").Descendants().Select(e => e.Name.LocalName).Distinct().Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            archive.Entries.Where(e => e.FullName.EndsWith(".rels", StringComparison.Ordinal)).SelectMany(e => Load(archive, e.FullName).Descendants()),
            e => e.Attribute("TargetMode") is not null);
        Assert.Equal(
            ["/xl/styles.xml", "/xl/workbook.xml", "/xl/worksheets/sheet1.xml"],
            Load(archive, "[Content_Types].xml").Descendants().Select(e => e.Attribute("PartName")?.Value).OfType<string>().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task C2_values_keep_type_precision_and_missing_cells()
    {
        var time = new DateTimeOffset(2026, 8, 1, 2, 3, 4, TimeSpan.Zero).AddTicks(5);
        const long exact = 999_999_999_999_999;
        var session = await ImportAsync(
            [Row(1, "=1+1", time, exact), Row(2, "", sent: 0), Row(3, null, sent: exact + 1), Row(4, "+1", sent: long.MaxValue), Row(5, " -1\t")]);

        var rows = await ExportOneAsync(Request(
            ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Xlsx,
            ExportField.LineNumber, ExportField.TimeUtc, ExportField.UriStem, ExportField.BytesSent), 5);

        Assert.Equal(
            [
                [new("A1", 's', "line_number"), new("B1", 's', "time_utc"), new("C1", 's', "uri_stem"), new("D1", 's', "bytes_sent")],
                [new("A2", 'n', "1"), new("B2", 's', "2026-08-01T02:03:04.0000005Z"), new("C2", 's', "=1+1"), new("D2", 'n', "999999999999999")],
                [new("A3", 'n', "2"), new("C3", 's', ""), new("D3", 'n', "0")],
                [new("A4", 'n', "3"), new("D4", 's', "1000000000000000")],
                [new("A5", 'n', "4"), new("C5", 's', "+1"), new("D5", 's', "9223372036854775807")],
                [new("A6", 'n', "5"), new("C6", 's', " -1\t")],
            ],
            rows);
    }

    [Fact]
    public async Task Column_widths_fit_the_longest_number_time_and_header()
    {
        var session = await ImportAsync([Row(1, "/", DateTimeOffset.UnixEpoch, XlsxRowWriter.MaxExactInteger)]);
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Xlsx);

        await ExportAsync(request);

        using var archive = ZipFile.OpenRead(Target);
        var widths = Load(archive, "xl/worksheets/sheet1.xml").Descendants(Main + "col").Select(c => (int)c.Attribute("width")!).ToList();
        Assert.Equal(request.Columns.Count, widths.Count);
        foreach (var (column, width) in request.Columns.Zip(widths))
        {
            Assert.True(width > column.Name.Length, column.Name);
            Assert.True(width > (column.Field switch { ExportField.TimeUtc => 28, ExportField.BytesSent or ExportField.BytesReceived or ExportField.TimeTaken => 19, _ => 0 }), column.Name);
        }
    }

    [Fact]
    public async Task C2_all_columns_match_the_preview()
    {
        var row = SampleData.Request(1, 2, null, "GET", "/", 200, 8) with
        {
            SubStatus = 4,
            Context = new(ClientOrigin.Forwarded(IPAddress.Parse("10.0.0.2"), IPAddress.Parse("192.0.2.10"))) { Referer = RefererInfo.Unknown },
        };
        var session = await ImportAsync([row], SampleData.Issue(1, 9, IssueKind.InvalidNumber, "time-taken"));

        foreach (var (scope, name) in new[]
                 {
                     (ExportScope.Requests(session.Id, SourceScope.All), "requests"), (ExportScope.Issues(session.Id, SourceScope.All), "issues"),
                 })
        {
            var request = Request(scope, ExportFormat.Xlsx);
            var rows = await ExportOneAsync(request, 1);

            Assert.Equal(request.Columns.Select(c => c.Name), rows[0].Select(c => c.Value));
            var expected = Assert.Single((await Store.GetPreviewAsync(request, 1, default)).Rows).Values
                .Zip(rows[0], (value, header) => (value, Reference: header.Reference[..^1] + "2"))
                .Where(v => !v.value.IsMissing)
                .Select(v => new Cell(v.Reference, v.value.Integer is null ? 's' : 'n', v.value.Text ?? $"{v.value.Integer}"));
            Assert.Equal(expected, rows[1]);
            using var archive = ZipFile.OpenRead(Target);
            Assert.Equal(name, Assert.Single(Sheets(archive)).Name);
        }
    }

    [Fact]
    public async Task C3_special_characters_read_back_unchanged()
    {
        string[] texts =
        [
            "<a href=\"x\">&amp;'</a>", "]]>", "a\r\nb\rc\nd\te", "\u0001\u000B\u001F", "\uFFFE\uFFFF", "_x0041_", "_x005F_x0041_", "__x000d___x", "_x00G1_",
            "中文😀", "  前後空白  ", $"/{new string('a', 14)}😀", "\u0085\u2028",
        ];
        var session = await ImportAsync(texts.Select((text, index) => Row(index + 1, text)));

        var rows = await ExportOneAsync(
            Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Xlsx, ExportField.UriStem), texts.Length);

        Assert.Equal(texts, rows.Skip(1).Select(r => Assert.Single(r).Value));
    }

    [Fact]
    public void C3_unpaired_surrogates_become_the_replacement_character() =>
        Assert.Equal("a\uFFFDb\uFFFD😀", XlsxRowWriter.Escape("a\uD83Db\uDE00😀"));

    [Fact]
    public async Task C3_no_rows_keeps_the_header()
    {
        var session = await ImportAsync([Row(1, "/")]);

        var rows = await ExportOneAsync(Request(ExportScope.Issues(session.Id, SourceScope.All), ExportFormat.Xlsx, ExportField.IssueKind), 0);

        Assert.Equal([new("A1", 's', "issue_kind")], Assert.Single(rows));
    }

    [Theory]
    [InlineData(ExportFormat.Xlsx)]
    [InlineData(ExportFormat.Csv)]
    public async Task C3_cells_over_the_excel_limit_fail_without_truncation(ExportFormat format)
    {
        const int limit = 32_767;
        // 上限以 Excel 看到的文字計算，跳脫後變長不受影響。
        var longest = new string('&', limit);
        var request = (SessionSummary session) => Request(ExportScope.Requests(session.Id, SourceScope.All), format, ExportField.UriStem);
        Assert.Equal(new ExportOutcome.Completed(1), await ExportAsync(request(await ImportAsync([Row(1, longest)])), To(Target, canOverwrite: true)));
        if (format == ExportFormat.Xlsx)
        {
            using var archive = ZipFile.OpenRead(Target);
            Assert.Equal(longest, Assert.Single(Rows(archive, "xl/worksheets/sheet1.xml")[1]).Value);
        }

        await File.WriteAllTextAsync(Target, Original);
        var outcome = await ExportAsync(request(await ImportAsync([Row(1, "/"), Row(2, longest + "a")])), To(Target, canOverwrite: true));

        // CSV 沒有這項限制。
        if (format == ExportFormat.Csv)
        {
            Assert.Equal(new ExportOutcome.Completed(2), outcome);
            return;
        }

        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.CellTooLong), outcome);
        AssertUntouched();
    }

    private static ExportRow[] Lines(ExportRequest request, int count)
    {
        var session = new SessionSummary(request.Scope.Session, [new(1, "a.log", SourceAttribution.Unknown, count, 0)]);
        var projection = new ExportProjection(request, session);
        return [.. Enumerable.Range(1, count).Select(n =>
        {
            var row = Row(n, null);
            return projection.Project(row with { Summary = row.Summary with { Key = new(session.Id, 1, n) } });
        })];
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(6, 2)]
    [InlineData(7, 3)]
    public async Task C3_sheets_split_at_the_limit_and_repeat_the_header(int count, int sheets)
    {
        var request = Request(ExportScope.Requests(new(Guid.NewGuid()), SourceScope.All), ExportFormat.Xlsx, ExportField.LineNumber);
        await using var stream = new MemoryStream();
        var writer = new XlsxRowWriter(stream, request.Columns, "requests", maxRows: 4);
        await writer.BeginAsync(default);
        foreach (var row in Lines(request, count))
        {
            await writer.WriteAsync(row, default);
        }

        await writer.CompleteAsync(default);

        using var archive = new ZipArchive(stream);
        var found = Sheets(archive);
        Assert.Equal(Enumerable.Range(1, sheets).Select(n => n == 1 ? "requests" : $"requests_{n}"), found.Select(s => s.Name));
        var contents = found.Select(s => Rows(archive, s.Path)).ToList();
        Assert.All(contents, rows => Assert.Equal(new Cell("A1", 's', "line_number"), Assert.Single(rows[0])));
        Assert.All(contents, rows => Assert.InRange(rows.Count, 1, 4));
        Assert.Equal(Enumerable.Range(1, count).Select(n => $"{n}"), contents.SelectMany(rows => rows.Skip(1)).Select(r => Assert.Single(r).Value));
        Assert.Equal(sheets, Load(archive, "[Content_Types].xml").Descendants().Count(e => e.Attribute("PartName")?.Value.Contains("/sheet") == true));
    }

    [Theory]
    [InlineData(1_048_575, 1)]
    [InlineData(1_048_576, 2)]
    public async Task C3_real_excel_row_limit(int count, int sheets)
    {
        var request = Request(ExportScope.Requests(new(Guid.NewGuid()), SourceScope.All), ExportFormat.Xlsx, ExportField.LineNumber);
        var row = Lines(request, 1)[0];
        await using var stream = new MemoryStream();
        var writer = new XlsxRowWriter(stream, request.Columns, "requests");
        await writer.BeginAsync(default);
        for (var n = 0; n < count; n++)
        {
            await writer.WriteAsync(row, default);
        }

        await writer.CompleteAsync(default);

        using var archive = new ZipArchive(stream);
        var found = Sheets(archive);
        Assert.Equal(sheets, found.Count);
        Assert.Equal(("1048576", 1_048_576), CountRows(found[0].Path));
        if (sheets == 2)
        {
            Assert.Equal(("2", 2), CountRows(found[1].Path));
        }

        (string? Last, int Count) CountRows(string path)
        {
            using var reader = XmlReader.Create(archive.GetEntry(path)!.Open());
            var (last, total) = ((string?)null, 0);
            while (reader.ReadToFollowing("row"))
            {
                (last, total) = (reader.GetAttribute("r"), total + 1);
            }

            return (last, total);
        }
    }
}
