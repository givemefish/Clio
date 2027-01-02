using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Clio.Application;
using Clio.Storage.Tests;
using Microsoft.VisualBasic.FileIO;

namespace Clio.Export.Tests;

/// <summary>005B B2、B3。資料經 DuckDB 匯出，再以不屬於產品的讀取器讀回。</summary>
public sealed class ExportServiceTests : StoreFixture
{
    private const string Original = "原有內容";

    private readonly string _output = Directory.CreateTempSubdirectory("clio 匯出's ").FullName;

    private string Target => Path.Combine(_output, "out.dat");

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(_output, recursive: true);
    }

    private static ExportRequest Request(ExportScope scope, ExportFormat format, params ExportField[] fields)
    {
        Assert.True(ExportRequest.TryCreate(
            scope, fields.Length > 0 ? fields : scope.AvailableColumns.Select(c => c.Field), format, out var request, out _));
        return request;
    }

    private ExportDestination To(string path, bool canOverwrite = false, params string[] locked)
    {
        Assert.True(ExportDestination.TryCreate(path, canOverwrite, [Root, .. locked], out var destination, out _));
        return destination;
    }

    private Task<ExportOutcome> ExportAsync(
        ExportRequest request, ExportDestination? destination = null, Action<ExportProgress>? progress = null,
        ExportFiles? files = null, CancellationToken cancellationToken = default) =>
        new ExportService(Store, files ?? new()).ExportAsync(
            request, destination ?? To(Target), new ActionProgress(progress ?? (_ => { })), cancellationToken);

    /// <summary>原檔沒有改變，也沒有遺留暫存檔。</summary>
    private void AssertUntouched()
    {
        Assert.Equal(Original, File.ReadAllText(Target));
        Assert.Equal([Target], Directory.GetFiles(_output));
    }

    private static RequestDetail Row(long line, string? uri, DateTimeOffset? time = null, long? sent = null) =>
        new(new(new(default, 1, line), time, null, uri, null, null), null, null, null, sent, null, []);

    private Task<SessionSummary> ImportAsync(IEnumerable<RequestDetail> rows, params IssueSummary[] issues) =>
        ImportAsync([SampleData.File(1, "a,b.log", SourceAttribution.Unknown, [.. rows], issues)]);

    /// <summary>.NET 內建、與產品無關的 CSV 讀取器。</summary>
    private static List<string[]> ReadCsv(string path)
    {
        using var parser = new TextFieldParser(path, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        var rows = new List<string[]>();
        while (!parser.EndOfData)
        {
            rows.Add(parser.ReadFields()!);
        }

        return rows;
    }

    [Fact]
    public async Task B2_csv_bytes_are_exact()
    {
        var time = new DateTimeOffset(2026, 8, 1, 2, 3, 4, TimeSpan.Zero).AddTicks(5);
        var session = await ImportAsync([Row(1, "/a,\"b\"\r\n中😀", time, long.MaxValue), Row(2, "", sent: 0), Row(3, null)]);

        var outcome = await ExportAsync(Request(
            ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv,
            ExportField.FileName, ExportField.TimeUtc, ExportField.UriStem, ExportField.BytesSent));

        Assert.Equal(new ExportOutcome.Completed(3), outcome);
        Assert.Equal(
            [
                0xEF, 0xBB, 0xBF,
                .. Encoding.UTF8.GetBytes(
                    "file_name,time_utc,uri_stem,bytes_sent\r\n"
                    + "\"a,b.log\",2026-08-01T02:03:04.0000005Z,\"/a,\"\"b\"\"\r\n中😀\",9223372036854775807\r\n"
                    + "\"a,b.log\",,\"\",0\r\n"
                    + "\"a,b.log\",,,\r\n"),
            ],
            await File.ReadAllBytesAsync(Target));
        Assert.Equal([Target], Directory.GetFiles(_output));
    }

    [Theory]
    [InlineData("=1+1", true)]
    [InlineData("+1", true)]
    [InlineData("-1", true)]
    [InlineData("@SUM(A1)", true)]
    [InlineData(" \t=1", true)]
    [InlineData("\r\n@x", true)]
    [InlineData("\u0001=1", true)]
    [InlineData("\u200B\uFEFF=1", true)]
    [InlineData("\u3000＝1", true)]
    [InlineData("－1", true)]
    [InlineData("/a=1", false)]
    [InlineData("'=1", false)]
    [InlineData("  ", false)]
    public async Task B2_csv_guards_text_that_looks_like_a_formula(string text, bool isGuarded)
    {
        var session = await ImportAsync([Row(1, text, sent: 5)]);

        await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv, ExportField.UriStem, ExportField.BytesSent));

        var expected = (isGuarded ? "'" : "") + text;
        var content = (await File.ReadAllTextAsync(Target)).Split("\r\n", 2)[1];
        Assert.Equal(text.Contains('\n') ? $"\"{expected}\",5\r\n" : $"{expected},5\r\n", content);
    }

    /// <summary>驗收 R1 的原始案例：全新的匯出只有一筆，代理對跨越內部區塊。</summary>
    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Json)]
    public async Task B2_surrogate_pair_in_the_first_row_is_kept(ExportFormat format)
    {
        var text = $"/{new string('a', 14)}😀";
        var session = await ImportAsync([Row(1, text)]);

        await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), format, ExportField.UriStem));

        var content = await File.ReadAllTextAsync(Target);
        Assert.DoesNotContain('\uFFFD', content);
        Assert.Equal(text, format == ExportFormat.Csv
            ? ReadCsv(Target)[1][0]
            : JsonDocument.Parse(content).RootElement[0].GetProperty("uri_stem").GetString());
    }

    /// <summary>每次都使用全新的格式物件，內部緩衝區不沿用前一列擴充後的大小。</summary>
    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Json)]
    public void B2_text_is_kept_at_every_offset_of_a_new_format(ExportFormat format)
    {
        var session = new SessionSummary(
            new(Guid.NewGuid()), [new(1, "中.log", SourceAttribution.Unknown, 1, 0)]);
        ExportField[][] selections = [[ExportField.UriStem], [ExportField.FileName, ExportField.UriStem, ExportField.BytesSent]];
        foreach (var fields in selections)
        {
            var request = Request(ExportScope.Requests(session.Id, SourceScope.All), format, fields);
            var projection = new ExportProjection(request, session);
            foreach (var text in Enumerable.Range(0, 600).SelectMany(n => new[] { $"/{new string('a', n)}😀", $"/{new string('中', n)}😀" }))
            {
                var row = Row(1, text, sent: 7);
                var output = new ArrayBufferWriter<byte>();
                RowFormat writer = format == ExportFormat.Csv ? new CsvFormat() : new JsonFormat();
                writer.Begin(output, request.Columns);
                output.ResetWrittenCount();
                writer.Write(output, projection.Project(row with { Summary = row.Summary with { Key = row.Summary.Key with { Session = session.Id } } }));

                var written = Encoding.UTF8.GetString(output.WrittenSpan);
                var expected = format == ExportFormat.Csv
                    ? (fields.Length == 1 ? $"{text}\r\n" : $"中.log,{text},7\r\n")
                    : text;
                var actual = format == ExportFormat.Csv ? written : JsonDocument.Parse(written).RootElement.GetProperty("uri_stem").GetString();
                Assert.Equal(expected, actual);
            }
        }
    }

    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Json)]
    public async Task B2_text_survives_every_buffer_boundary(ExportFormat format)
    {
        // 多列連續匯出時，代理對與中文字的起點逐一移動。最後數筆跨越 64 KB 的寫入門檻與 1 MB 以上的編碼區塊。
        int[] lengths = [.. Enumerable.Range(0, 600), 4095, 8191, 16_383, 32_767, 65_533, 65_534, 65_535, 65_536, 1_048_575, 1_048_576];
        string[] texts = [.. lengths.SelectMany(n => new[] { $"/{new string('a', n)}😀", $"/{new string('中', n)}😀,\"文\"" })];
        var session = await ImportAsync(texts.Select((text, index) => Row(index + 1, text, sent: index)));

        foreach (var fields in new ExportField[][] { [ExportField.UriStem], [ExportField.FileName, ExportField.UriStem, ExportField.BytesSent] })
        {
            await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), format, fields), To(Target, canOverwrite: true));

            var column = fields.Length == 1 ? 0 : 1;
            List<string?> read;
            if (format == ExportFormat.Csv)
            {
                read = [.. ReadCsv(Target).Skip(1).Select(r => r[column])];
            }
            else
            {
                using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(Target));
                read = [.. document.RootElement.EnumerateArray().Select(r => r.GetProperty("uri_stem").GetString())];
            }

            Assert.Equal(texts.Length, read.Count);
            // 不使用集合比較，避免失敗訊息列出數 MB 的文字。
            Assert.Equal([], Enumerable.Range(0, texts.Length).Where(i => texts[i] != read[i]).Select(i => lengths[i / 2]));
        }
    }

    [Fact]
    public async Task B2_json_keeps_null_exact_integers_and_original_text()
    {
        var time = new DateTimeOffset(2026, 8, 1, 2, 3, 4, TimeSpan.Zero).AddTicks(5);
        var session = await ImportAsync([Row(1, "=\"中\"\r\n", time, long.MaxValue), Row(2, "", sent: 0), Row(3, null)]);

        var outcome = await ExportAsync(Request(
            ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Json, ExportField.LineNumber, ExportField.TimeUtc, ExportField.UriStem, ExportField.BytesSent));

        Assert.Equal(new ExportOutcome.Completed(3), outcome);
        var bytes = await File.ReadAllBytesAsync(Target);
        Assert.Equal((byte)'[', bytes[0]);
        using var document = JsonDocument.Parse(bytes);
        Assert.Equal(
            [
                ("""{"line_number":1,"time_utc":"2026-08-01T02:03:04.0000005Z","uri_stem":"=\"中\"\r\n","bytes_sent":9223372036854775807}""", "=\"中\"\r\n"),
                ("""{"line_number":2,"time_utc":null,"uri_stem":"","bytes_sent":0}""", ""),
                ("""{"line_number":3,"time_utc":null,"uri_stem":null,"bytes_sent":null}""", null),
            ],
            document.RootElement.EnumerateArray().Select(r => (r.GetRawText().Replace("\\u0022", "\\\""), r.GetProperty("uri_stem").GetString())));
    }

    [Theory]
    [InlineData(ExportFormat.Csv, "issue_kind\r\n")]
    [InlineData(ExportFormat.Json, "[]\n")]
    public async Task B2_no_rows_is_still_a_valid_file(ExportFormat format, string expected)
    {
        var session = await ImportAsync([Row(1, "/")]);

        Assert.Equal(
            new ExportOutcome.Completed(0),
            await ExportAsync(Request(ExportScope.Issues(session.Id, SourceScope.All), format, ExportField.IssueKind)));
        Assert.Equal(expected, await File.ReadAllTextAsync(Target));
    }

    [Fact]
    public async Task B2_a_single_missing_column_does_not_lose_the_row()
    {
        var session = await ImportAsync([Row(1, null), Row(2, "/x")]);

        await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv, ExportField.UriStem));

        Assert.Equal([["uri_stem"], [""], ["/x"]], ReadCsv(Target));
    }

    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Json)]
    public async Task B4_many_batches_match_row_by_row(ExportFormat format)
    {
        // 超過兩批。每 3 筆同時刻，每 11 筆缺時，行號反向寫入。
        const int count = 20_011;
        var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);
        static string Uri(int n) => n % 5 == 0 ? $"/{n},\"中\"" : $"/{n}";
        var session = await ImportAsync(
            Enumerable.Range(1, count).Reverse().Select(n => Row(n, Uri(n), n % 11 == 0 ? null : start.AddTicks(n / 3), n)),
            SampleData.Issue(1, count + 1, IssueKind.LineTooLong));
        var reports = new List<ExportProgress>();

        var outcome = await ExportAsync(Request(
            ExportScope.Requests(session.Id, SourceScope.All), format, ExportField.LineNumber, ExportField.TimeUtc, ExportField.UriStem, ExportField.BytesSent),
            progress: reports.Add);

        Assert.Equal(new ExportOutcome.Completed(count), outcome);
        Assert.Equal((new(0, count), new(count, count)), (reports[0], reports[^1]));
        Assert.Equal(reports.OrderBy(r => r.WrittenRows), reports);
        Assert.True(reports.Count > 3);
        var expected = Enumerable.Range(1, count).OrderBy(n => n % 11 == 0).ThenBy(n => n).Select(n => string.Join('|',
            n, n % 11 == 0 ? "" : $"2026-08-01T00:00:00.{(n / 3).ToString("D7", CultureInfo.InvariantCulture)}Z", Uri(n), n));
        if (format == ExportFormat.Csv)
        {
            Assert.Equal(expected, ReadCsv(Target).Skip(1).Select(r => string.Join('|', r)));
        }
        else
        {
            using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(Target));
            Assert.Equal(expected, document.RootElement.EnumerateArray().Select(r => string.Join('|', r.EnumerateObject().Select(p => p.Value.ToString()))));
        }
    }

    [Theory]
    [InlineData(ExportFormat.Csv)]
    [InlineData(ExportFormat.Json)]
    public async Task B2_file_matches_the_preview(ExportFormat format)
    {
        var request = SampleData.Request(1, 2, null, "GET", "/", 200, null) with
        {
            Context = new(ClientOrigin.Forwarded(IPAddress.Parse("10.0.0.2"), IPAddress.Parse("192.0.2.10"))) { Referer = RefererInfo.Unknown },
        };
        var session = await ImportAsync([request], SampleData.Issue(1, 9, IssueKind.InvalidNumber, "time-taken"));

        foreach (var scope in new[] { ExportScope.Requests(session.Id, SourceScope.All), ExportScope.Issues(session.Id, SourceScope.All) })
        {
            var export = Request(scope, format);
            Assert.Equal(new ExportOutcome.Completed(1), await ExportAsync(export, To(Target, canOverwrite: true)));
            var expected = Assert.Single((await Store.GetPreviewAsync(export, 1, default)).Rows).Values.Select(v => v.Text ?? $"{v.Integer}");
            string[] names, values;
            if (format == ExportFormat.Csv)
            {
                var rows = ReadCsv(Target);
                (names, values) = (rows[0], Assert.Single(rows.Skip(1)));
            }
            else
            {
                using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(Target));
                var properties = Assert.Single(document.RootElement.EnumerateArray()).EnumerateObject().ToList();
                (names, values) = ([.. properties.Select(p => p.Name)], [.. properties.Select(p => p.Value.ToString())]);
            }

            Assert.Equal(export.Columns.Select(c => c.Name), names);
            Assert.Equal(expected, values);
        }
    }

    [Fact]
    public async Task B3_existing_file_is_replaced_only_after_confirmation()
    {
        var session = await ImportAsync([Row(1, "/")]);
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv, ExportField.UriStem);
        await File.WriteAllTextAsync(Target, Original);

        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DestinationExists), await ExportAsync(request));
        AssertUntouched();

        Assert.Equal(new ExportOutcome.Completed(1), await ExportAsync(request, To(Target, canOverwrite: true)));
        Assert.Equal("uri_stem\r\n/\r\n", await File.ReadAllTextAsync(Target));
        Assert.Equal([Target], Directory.GetFiles(_output));
    }

    [Fact]
    public async Task B3_file_created_during_the_export_is_kept()
    {
        var session = await ImportAsync([Row(1, "/")]);

        var outcome = await ExportAsync(
            Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv), progress: _ => File.WriteAllText(Target, Original));

        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DestinationExists), outcome);
        AssertUntouched();
    }

    [Theory]
    [InlineData("before")]
    [InlineData("first")]
    [InlineData("last")]
    [InlineData("release")]
    public async Task B3_cancellation_keeps_the_original(string when)
    {
        var session = await ImportAsync(Enumerable.Range(1, 20_001).Select(n => Row(n, "/")));
        await File.WriteAllTextAsync(Target, Original);
        using var cancellation = new CancellationTokenSource();
        if (when == "before")
        {
            await cancellation.CancelAsync();
        }

        var outcome = await ExportAsync(
            Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Json), To(Target, canOverwrite: true),
            progress =>
            {
                if (progress.WrittenRows == (when == "last" ? progress.TotalRows : 10_000))
                {
                    if (when == "release")
                    {
                        Store.ReleaseAsync(session.Id).GetAwaiter().GetResult();
                    }
                    else
                    {
                        cancellation.Cancel();
                    }
                }
            },
            cancellationToken: cancellation.Token);

        Assert.Equal(new ExportOutcome.Canceled(), outcome);
        AssertUntouched();
    }

    [Fact]
    public async Task B3_released_session_is_reported_as_canceled()
    {
        var session = await ImportAsync([Row(1, "/")]);
        await Store.ReleaseAsync(session.Id);

        Assert.Equal(
            new ExportOutcome.Canceled(), await ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv)));
        Assert.Empty(Directory.GetFiles(_output));
    }

    [Fact]
    public async Task B3_full_disk_keeps_the_original_and_reports_leftovers()
    {
        var session = await ImportAsync(Enumerable.Range(1, 5000).Select(n => Row(n, $"/SECRET/{n}")));
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv);
        await File.WriteAllTextAsync(Target, Original);

        var outcome = await ExportAsync(request, To(Target, canOverwrite: true), files: new FaultyFiles { Capacity = 100_000 });
        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DiskFull), outcome);
        AssertUntouched();

        var stuck = new FaultyFiles { Capacity = 100_000, CanDelete = false };
        outcome = await ExportAsync(request, To(Target, canOverwrite: true), files: stuck);
        var leftover = Assert.Single(Directory.GetFiles(_output), f => f != Target);
        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DiskFull) { LeftoverPath = leftover }, outcome);
        Assert.Equal(Original, await File.ReadAllTextAsync(Target));
    }

    [Fact]
    public async Task B3_unreadable_session_keeps_the_original()
    {
        var session = await ImportAsync([Row(1, "/")]);
        await File.WriteAllTextAsync(Target, Original);

        var outcome = await ExportAsync(
            Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv), To(Target, canOverwrite: true),
            progress =>
            {
                if (progress.WrittenRows == 0)
                {
                    Raw(session.Id, "DROP TABLE requests");
                }
            });

        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.QueryFailure), outcome);
        AssertUntouched();
    }

    [Fact]
    public async Task B3_unexpected_errors_still_remove_the_temporary_file()
    {
        var session = await ImportAsync([Row(1, "/")]);

        await Assert.ThrowsAsync<FormatException>(() => ExportAsync(
            Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv), progress: _ => throw new FormatException()));

        Assert.Empty(Directory.GetFiles(_output));
    }

    [Fact]
    public async Task B3_unusable_destinations_are_refused_before_writing()
    {
        var session = await ImportAsync([Row(1, "/")]);
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv);

        Assert.Equal(
            new ExportOutcome.Failed(ExportFailureReason.DirectoryNotFound),
            await ExportAsync(request, To(Path.Combine(_output, "none", "a.csv"))));
        Directory.CreateDirectory(Target);
        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.AccessDenied), await ExportAsync(request, To(Target, canOverwrite: true)));
        Assert.Empty(Directory.GetFiles(_output));
        Assert.Throws<NotSupportedException>(() =>
        {
            _ = ExportAsync(Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Xlsx));
        });
    }

    [WindowsFact]
    public async Task B3_aliases_of_protected_files_are_refused()
    {
        var session = await ImportAsync([Row(1, "/")]);
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv);
        var logs = Directory.CreateDirectory(Path.Combine(_output, "long folder name")).FullName;
        var log = Path.Combine(logs, "input file.log");
        await File.WriteAllTextAsync(log, Original);
        Command($"mklink /H \"{_output}\\hard.log\" \"{log}\"");
        Command($"mklink /J \"{_output}\\junction\" \"{logs}\"");
        Command($"mklink /J \"{_output}\\session\" \"{Store.Find(session.Id)!.Directory}\"");

        // 輸入檔案本身仍由其他程式開啟時也要能辨識。
        await using var reading = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None);
        string[] aliases =
        [
            Path.Combine(_output, "hard.log"), Path.Combine(_output, "junction", "input file.log"),
            @"\\?\" + log, Path.Combine(_output, "session", "new.csv"), Path.Combine(_output, "session", "session.duckdb"),
        ];
        foreach (var alias in aliases)
        {
            Assert.Equal(
                new ExportOutcome.Failed(ExportFailureReason.DestinationProtected), await ExportAsync(request, To(alias, canOverwrite: true, log)));
        }

        // 同一目錄的其他檔案不受影響。
        Assert.Equal(
            new ExportOutcome.Completed(1), await ExportAsync(request, To(Path.Combine(_output, "junction", "out.csv"), false, log)));
        await reading.DisposeAsync();
        Assert.Equal(Original, await File.ReadAllTextAsync(log));
        Directory.Delete(Path.Combine(_output, "junction"));
        Directory.Delete(Path.Combine(_output, "session"));
    }

    [WindowsFact]
    public async Task B3_locked_and_read_only_destinations_are_kept()
    {
        var session = await ImportAsync([Row(1, "/")]);
        var request = Request(ExportScope.Requests(session.Id, SourceScope.All), ExportFormat.Csv);
        await File.WriteAllTextAsync(Target, Original);

        await using (new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DestinationInUse), await ExportAsync(request, To(Target, canOverwrite: true)));
        }

        // 匯出期間才被開啟。
        FileStream? opened = null;
        var outcome = await ExportAsync(
            request, To(Target, canOverwrite: true), _ => opened ??= new(Target, FileMode.Open, FileAccess.Read, FileShare.Read));
        await opened!.DisposeAsync();
        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.DestinationInUse), outcome);

        File.SetAttributes(Target, FileAttributes.ReadOnly);
        outcome = await ExportAsync(request, To(Target, canOverwrite: true));
        File.SetAttributes(Target, FileAttributes.Normal);
        Assert.Equal(new ExportOutcome.Failed(ExportFailureReason.AccessDenied), outcome);
        AssertUntouched();
    }

    private static void Command(string text)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c {text}") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class ActionProgress(Action<ExportProgress> handler) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => handler(value);
    }

    /// <summary>寫到指定容量後回報磁碟已滿，也可模擬無法刪除。</summary>
    private sealed class FaultyFiles : ExportFiles
    {
        public int Capacity { get; init; }

        public bool CanDelete { get; init; } = true;

        public override Stream Create(string path) => new LimitedStream(path, Capacity);

        public override void Delete(string path)
        {
            if (!CanDelete)
            {
                throw new IOException(path);
            }

            base.Delete(path);
        }

        private sealed class LimitedStream(string path, int capacity) : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0)
        {
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
                Length + buffer.Length > capacity
                    ? throw new IOException($"{Name} 磁碟已滿", unchecked((int)0x80070070))
                    : base.WriteAsync(buffer, cancellationToken);
        }
    }
}
