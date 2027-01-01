using System.Text;

namespace Clio.W3c.Tests;

public class W3cLogParserTests
{
    private static readonly string[] SampleA =
    [
        "#Version: 1.0",
        "#Fields: date time cs-uri-stem sc-status time-taken sc-bytes",
        "2026-08-01 14:00:00 /orders 200 0 4294967296",
        "#Fields: sc-status cs-uri-stem time-taken x-trace",
        "503 /orders - t-7",
        "500 /broken",
        "200 /health 8 t-9",
    ];

    private static readonly string[] SampleB =
    [
        "404 /orphan 1 t-0",
        "#Fields: cs-uri-stem sc-status time-taken",
        "/cart 500 bad",
        "/cart 500 12",
    ];

    // ---- 任務書固定驗收樣本 ----

    [Theory]
    [InlineData("\n", false, true)]
    [InlineData("\n", false, false)]
    [InlineData("\n", true, true)]
    [InlineData("\r\n", false, true)]
    [InlineData("\r\n", true, true)]
    [InlineData("\r\n", true, false)]
    public async Task Acceptance_samples_match_line_by_line(string newline, bool bom, bool finalNewline)
    {
        var parser = new W3cLogParser();
        var a = await Parse(Encode(SampleA, newline, bom, finalNewline), "A.log", parser);
        var b = await Parse(Encode(SampleB, newline, bom, finalNewline), "B.log", parser);

        Assert.Equal([3, 5, 6, 7], a.Select(r => r.LineNumber));
        Assert.All(a, r => Assert.Equal("A.log", r.Source));

        var a3 = Assert.IsType<W3cLogEntry>(a[0]);
        Assert.Equal(new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), a3.Timestamp);
        Assert.Equal(TimeSpan.Zero, a3.Timestamp!.Value.Offset);
        Assert.Equal("/orders", a3.GetValue("cs-uri-stem"));
        Assert.Equal(200, a3.Status);
        Assert.Equal(0, a3.TimeTakenMilliseconds);
        Assert.Equal(4294967296, a3.BytesSent);

        var a5 = Assert.IsType<W3cLogEntry>(a[1]);
        Assert.Equal("/orders", a5.GetValue("cs-uri-stem"));
        Assert.Equal(503, a5.Status);
        Assert.Null(a5.TimeTakenMilliseconds);
        Assert.Null(a5.BytesSent);
        Assert.Null(a5.Timestamp);
        Assert.Equal("t-7", a5.GetValue("x-trace"));

        Assert.Equal(W3cParseErrorKind.FieldCountMismatch, Assert.IsType<W3cParseError>(a[2]).Kind);

        var a7 = Assert.IsType<W3cLogEntry>(a[3]);
        Assert.Equal("/health", a7.GetValue("cs-uri-stem"));
        Assert.Equal(200, a7.Status);
        Assert.Equal(8, a7.TimeTakenMilliseconds);
        Assert.Equal("t-9", a7.GetValue("x-trace"));

        Assert.Equal([1, 3, 4], b.Select(r => r.LineNumber));
        Assert.All(b, r => Assert.Equal("B.log", r.Source));
        Assert.Equal(W3cParseErrorKind.MissingFieldsDirective, Assert.IsType<W3cParseError>(b[0]).Kind);

        var b3 = Assert.IsType<W3cParseError>(b[1]);
        Assert.Equal(W3cParseErrorKind.InvalidNumber, b3.Kind);
        Assert.Equal("time-taken", b3.FieldName);

        var b4 = Assert.IsType<W3cLogEntry>(b[2]);
        Assert.Equal("/cart", b4.GetValue("cs-uri-stem"));
        Assert.Equal(500, b4.Status);
        Assert.Equal(12, b4.TimeTakenMilliseconds);

        var all = a.Concat(b).ToList();
        Assert.Equal(4, all.OfType<W3cLogEntry>().Count());
        Assert.Equal(3, all.OfType<W3cParseError>().Count());
    }

    // ---- 欄位對應與型別 ----

    [Theory]
    [InlineData("sc-status sc-substatus sc-win32-status sc-bytes cs-bytes time-taken", "500 19 2148074254 5000000001 6000000002 7")]
    [InlineData("time-taken cs-bytes sc-bytes sc-win32-status sc-substatus sc-status", "7 6000000002 5000000001 2148074254 19 500")]
    public async Task All_numeric_fields_map_by_name(string fields, string row)
    {
        var entry = Assert.IsType<W3cLogEntry>(Assert.Single(await Parse($"#Fields: {fields}\n{row}\n")));

        Assert.Equal(500, entry.Status);
        Assert.Equal(19, entry.SubStatus);
        Assert.Equal(2148074254, entry.Win32Status);
        Assert.Equal(5000000001, entry.BytesSent);
        Assert.Equal(6000000002, entry.BytesReceived);
        Assert.Equal(7, entry.TimeTakenMilliseconds);
    }

    [Theory]
    [InlineData("0 0 0 0 0 0", 0)]
    [InlineData("- - - - - -", null)]
    public async Task Zero_is_kept_and_dash_is_missing(string row, int? expected)
    {
        var entry = Assert.IsType<W3cLogEntry>(Assert.Single(await Parse(
            $"#Fields: sc-status sc-substatus sc-win32-status sc-bytes cs-bytes time-taken\n{row}")));

        Assert.Equal(expected, entry.Status);
        Assert.Equal(expected, entry.SubStatus);
        Assert.Equal(expected, entry.Win32Status);
        Assert.Equal(expected, entry.BytesSent);
        Assert.Equal(expected, entry.BytesReceived);
        Assert.Equal(expected, entry.TimeTakenMilliseconds);
    }

    [Fact]
    public async Task Raw_values_are_kept_undecoded()
    {
        var entry = Assert.IsType<W3cLogEntry>(Assert.Single(await Parse(
            "#Fields: cs-uri-stem cs-uri-query X-Trace\n/a%20b q=%E8%A8%82+單 -")));

        Assert.Equal("/a%20b", entry.GetValue("cs-uri-stem"));
        Assert.Equal("q=%E8%A8%82+單", entry.GetValue("cs-uri-query"));
        Assert.Equal("-", entry.GetRawValue("x-trace"));
        Assert.Null(entry.GetValue("x-trace"));
        Assert.Null(entry.GetRawValue("not-listed"));
        Assert.Equal(["cs-uri-stem", "cs-uri-query", "X-Trace"], entry.FieldNames);
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1,000")]
    [InlineData("1.5")]
    [InlineData("9223372036854775808")]
    public async Task Invalid_numbers_are_reported_and_parsing_continues(string value)
    {
        var results = await Parse($"#Fields: sc-status time-taken\n200 {value}\n200 1");

        var error = Assert.IsType<W3cParseError>(results[0]);
        Assert.Equal((W3cParseErrorKind.InvalidNumber, "time-taken", 2L), (error.Kind, error.FieldName, error.LineNumber));
        Assert.Equal(1, Assert.IsType<W3cLogEntry>(results[1]).TimeTakenMilliseconds);
    }

    // 驗收 R2：long.TryParse 會忽略尾端的 NUL，損壞的值不能算成功。
    [Theory]
    [InlineData("sc-status")]
    [InlineData("sc-substatus")]
    [InlineData("sc-win32-status")]
    [InlineData("sc-bytes")]
    [InlineData("cs-bytes")]
    [InlineData("time-taken")]
    public async Task Numbers_containing_nul_are_reported_and_parsing_continues(string field)
    {
        foreach (var value in new[] { "12\0", "12\0\0", "\012", "1\02", "\0" })
        {
            var results = await Parse($"#Fields: {field}\n{value}\n9");

            Assert.Equal(2, results.Count);
            var error = Assert.IsType<W3cParseError>(results[0]);
            Assert.Equal((W3cParseErrorKind.InvalidNumber, field, 2L), (error.Kind, error.FieldName, error.LineNumber));
            Assert.DoesNotContain('\0', error.ToString());
            Assert.DoesNotContain("12", error.Message.Replace(field, ""));
            var entry = Assert.IsType<W3cLogEntry>(results[1]);
            Assert.Equal("9", entry.GetValue(field));
        }
    }

    [Theory]
    [InlineData("2026-08-01\0 14:00:00")]
    [InlineData("2026-08-01 14:00:00\0")]
    public async Task Date_time_containing_nul_is_reported(string row)
    {
        var error = Assert.IsType<W3cParseError>(Assert.Single(await Parse($"#Fields: date time\n{row}")));
        Assert.Equal(W3cParseErrorKind.InvalidDateTime, error.Kind);
    }

    [Fact]
    public async Task Status_beyond_32_bits_is_an_error_not_truncated()
    {
        var error = Assert.IsType<W3cParseError>(Assert.Single(await Parse("#Fields: sc-status\n4294967496")));
        Assert.Equal("sc-status", error.FieldName);
    }

    [Theory]
    [InlineData("2026-08-01 -")]
    [InlineData("- 14:00:00")]
    public async Task Timestamp_needs_both_date_and_time(string row)
    {
        var entry = Assert.IsType<W3cLogEntry>(Assert.Single(await Parse($"#Fields: date time\n{row}")));
        Assert.Null(entry.Timestamp);
    }

    [Theory]
    [InlineData("2026-13-01 14:00:00")]
    [InlineData("2026-08-01 25:00:00")]
    [InlineData("08/01/2026 14:00:00")]
    public async Task Invalid_date_time_is_reported(string row)
    {
        var error = Assert.IsType<W3cParseError>(Assert.Single(await Parse($"#Fields: date time\n{row}")));
        Assert.Equal(W3cParseErrorKind.InvalidDateTime, error.Kind);
    }

    // ---- 行與欄位定義 ----

    [Fact]
    public async Task Blank_lines_and_comments_count_as_physical_lines()
    {
        var results = await Parse("\r\n#Software: IIS\n\n#Fields: sc-status\n\r\n200\n#Date: x\n\n404 extra\n");

        Assert.Equal(6, Assert.IsType<W3cLogEntry>(results[0]).LineNumber);
        Assert.Equal(9, Assert.IsType<W3cParseError>(results[1]).LineNumber);
        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task Lone_carriage_return_does_not_shift_line_numbers()
    {
        var results = await Parse("#Fields: cs-uri-stem\n/a\rb\n/c\n");

        Assert.Equal([2, 3], results.Select(r => r.LineNumber));
        Assert.Equal("/a\rb", Assert.IsType<W3cLogEntry>(results[0]).GetValue("cs-uri-stem"));
    }

    // 驗收 R1：CR 只有在 LF 之前才是換行的一部分。
    [Theory]
    [InlineData("abc\r\n", "abc")]
    [InlineData("abc\n", "abc")]
    [InlineData("abc\r", "abc\r")]
    [InlineData("abc", "abc")]
    public async Task Carriage_return_is_removed_only_before_line_feed(string row, string expected)
    {
        foreach (var chunkSize in new[] { 1, int.MaxValue })
        {
            var stream = new ChunkedStream(Encoding.UTF8.GetBytes($"#Fields: x-trace\n{row}"), chunkSize);
            var entry = Assert.IsType<W3cLogEntry>(Assert.Single(await Collect(new W3cLogParser().ParseAsync(stream, "x"))));

            Assert.Equal(2, entry.LineNumber);
            Assert.Equal(expected, entry.GetRawValue("x-trace"));
        }
    }

    // 驗收 R1：檔尾的 CR 是資料，計入單行長度。
    [Theory]
    [InlineData(99, "\r", true)]
    [InlineData(100, "\r", false)]
    [InlineData(100, "\r\n", true)]
    [InlineData(100, "", true)]
    public async Task Trailing_carriage_return_counts_toward_the_length_limit(int length, string ending, bool accepted)
    {
        var text = $"#Fields: x-trace\n{new string('a', length)}{ending}";
        foreach (var chunkSize in new[] { 1, int.MaxValue })
        {
            var stream = new ChunkedStream(Encoding.UTF8.GetBytes(text), chunkSize);
            var result = Assert.Single(await Collect(new W3cLogParser(maxLineLength: 100).ParseAsync(stream, "x")));

            Assert.Equal(accepted, result is W3cLogEntry);
            if (result is W3cParseError error)
            {
                Assert.Equal(W3cParseErrorKind.LineTooLong, error.Kind);
            }
        }
    }

    [Theory]
    [InlineData("#Fields:")]
    [InlineData("#Fields: sc-status SC-Status")]
    public async Task Invalid_fields_directive_is_reported_and_old_mapping_is_dropped(string directive)
    {
        var results = await Parse($"#Fields: sc-status\n200\n{directive}\n404\n#Fields: time-taken\n5");

        Assert.Equal([2, 3, 4, 6], results.Select(r => r.LineNumber));
        Assert.Equal(W3cParseErrorKind.InvalidFieldsDirective, Assert.IsType<W3cParseError>(results[1]).Kind);
        Assert.Equal(W3cParseErrorKind.MissingFieldsDirective, Assert.IsType<W3cParseError>(results[2]).Kind);
        Assert.Equal(5, Assert.IsType<W3cLogEntry>(results[3]).TimeTakenMilliseconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uFEFF")]
    [InlineData("#Fields: sc-status\n")]
    public async Task Input_without_rows_yields_nothing(string text) => Assert.Empty(await Parse(text));

    [Fact]
    public async Task Diagnostics_do_not_contain_row_values()
    {
        var results = await Parse(
            "secret-0 x\n#Fields: date time cs(Cookie) sc-status\nsecret-1\nsecret-2 secret-3 secret-4 200\n2026-08-01 14:00:00 secret-5 secret-6");

        Assert.Equal(4, results.Count);
        Assert.All(results, r => Assert.DoesNotContain("secret", Assert.IsType<W3cParseError>(r).ToString()));
    }

    // ---- 串流、長行與取消 ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public async Task Small_chunks_do_not_change_results(int chunkSize)
    {
        var data = Encode(["#Fields: cs-uri-stem sc-status", "/訂單/😀 200", "/b 404"], "\r\n", bom: true, finalNewline: false);
        var results = await Collect(new W3cLogParser().ParseAsync(new ChunkedStream(data, chunkSize), "x"));

        Assert.Equal([2, 3], results.Select(r => r.LineNumber));
        Assert.Equal("/訂單/😀", Assert.IsType<W3cLogEntry>(results[0]).GetValue("cs-uri-stem"));
        Assert.Equal(404, Assert.IsType<W3cLogEntry>(results[1]).Status);
    }

    [Fact]
    public async Task Results_arrive_before_the_input_ends_and_pending_read_can_be_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var stream = new StallingStream("#Fields: sc-status\n200\n"u8.ToArray());
        await using var results = new W3cLogParser().ParseAsync(stream, "x", cancellation.Token).GetAsyncEnumerator();

        Assert.True(await results.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(200, Assert.IsType<W3cLogEntry>(results.Current).Status);

        var pending = results.MoveNextAsync().AsTask();
        Assert.False(pending.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Cancellation_takes_effect_on_the_next_buffered_row()
    {
        using var cancellation = new CancellationTokenSource();
        using var stream = new MemoryStream("#Fields: sc-status\n200\n201\n202\n"u8.ToArray());
        var seen = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in new W3cLogParser().ParseAsync(stream, "x", cancellation.Token))
            {
                seen++;
                cancellation.Cancel();
            }
        });

        Assert.Equal(1, seen);
    }

    [Fact]
    public async Task Stopping_early_reads_only_a_small_part_of_a_large_input()
    {
        // 約 1 GB 的虛擬輸入，實際只會讀取緩衝區大小。
        var stream = new RepeatingStream("#Fields: sc-status\n"u8.ToArray(), "200\n"u8.ToArray(), 250_000_000);

        await foreach (var _ in new W3cLogParser().ParseAsync(stream, "x"))
        {
            break;
        }

        Assert.InRange(stream.BytesRead, 1, 256 * 1024);
    }

    [Fact]
    public async Task Overlong_line_is_skipped_with_bounded_memory()
    {
        // 64 MB 沒有換行的資料，接著才是檔案結尾。
        var stream = new RepeatingStream("#Fields: sc-status\n200\n"u8.ToArray(), "x"u8.ToArray(), 64 * 1024 * 1024);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var results = await Collect(new W3cLogParser(maxLineLength: 1024).ParseAsync(stream, "x"));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(200, Assert.IsType<W3cLogEntry>(results[0]).Status);
        var error = Assert.IsType<W3cParseError>(results[1]);
        Assert.Equal((W3cParseErrorKind.LineTooLong, 3L), (error.Kind, error.LineNumber));
        Assert.Equal(2, results.Count);
        Assert.InRange(allocated, 0, 4 * 1024 * 1024);
    }

    [Theory]
    [InlineData(100, "\r\n", true)]
    [InlineData(101, "\r\n", false)]
    [InlineData(100, "\n", true)]
    [InlineData(101, "\n", false)]
    [InlineData(200_000, "\r\n", false)]
    public async Task Line_length_limit_is_exact_and_parsing_continues(int length, string newline, bool accepted)
    {
        var text = $"#Fields: cs-uri-stem{newline}{new string('a', length)}{newline}/next{newline}";
        foreach (var chunkSize in new[] { 1, int.MaxValue })
        {
            var stream = new ChunkedStream(Encoding.UTF8.GetBytes(text), chunkSize);
            var results = await Collect(new W3cLogParser(maxLineLength: 100).ParseAsync(stream, "x"));

            Assert.Equal(accepted, results[0] is W3cLogEntry);
            Assert.Equal("/next", Assert.IsType<W3cLogEntry>(results[1]).GetValue("cs-uri-stem"));
            Assert.Equal(3, results[1].LineNumber);
        }
    }

    [Fact]
    public async Task Long_line_beyond_the_initial_buffer_is_kept_intact()
    {
        var value = new string('a', 300_000) + "z";
        var results = await Parse($"#Fields: cs-uri-stem\n{value}\n/next");

        Assert.Equal(value, Assert.IsType<W3cLogEntry>(results[0]).GetValue("cs-uri-stem"));
        Assert.Equal("/next", Assert.IsType<W3cLogEntry>(results[1]).GetValue("cs-uri-stem"));
    }

    [Fact]
    public async Task File_open_for_writing_can_be_parsed()
    {
        var path = Path.GetTempFileName();
        try
        {
            await using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            await writer.WriteAsync("#Fields: sc-status\n200\n"u8.ToArray());
            await writer.FlushAsync();

            var result = Assert.Single(await Collect(new W3cLogParser().ParseFileAsync(path)));
            Assert.Equal(path, result.Source);
            Assert.Equal(2, result.LineNumber);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Encode(string[] lines, string newline, bool bom, bool finalNewline) =>
        Encoding.UTF8.GetBytes((bom ? "\uFEFF" : "") + string.Join(newline, lines) + (finalNewline ? newline : ""));

    private static Task<List<W3cParseResult>> Parse(string text) => Parse(Encoding.UTF8.GetBytes(text), "test.log", new W3cLogParser());

    private static async Task<List<W3cParseResult>> Parse(byte[] data, string source, W3cLogParser parser)
    {
        using var stream = new MemoryStream(data);
        return await Collect(parser.ParseAsync(stream, source));
    }

    private static async Task<List<W3cParseResult>> Collect(IAsyncEnumerable<W3cParseResult> results)
    {
        var list = new List<W3cParseResult>();
        await foreach (var result in results)
        {
            list.Add(result);
        }

        return list;
    }
}
