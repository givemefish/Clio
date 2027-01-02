using System.IO;
using Clio.Application;

namespace Clio.Application.Tests;

/// <summary>樣本 T 的一筆請求。</summary>
internal sealed record SampleRow(
    int Source, long Line, string? Time, string Path, int? Status, long? Milliseconds, long? Sent, long? Received)
{
    public long? Ticks => Time is null ? null : SampleT.At(Time);
}

/// <summary>對帳表的一列。未知的 P95 與傳輸量為 <see langword="null"/>。</summary>
internal sealed record SampleTotals(
    long Requests, long ServerErrors, long WithStatus, long Matches,
    long? P95, long P95Samples, long? Sent, long SentSamples, long? Received, long ReceivedSamples);

/// <summary>
/// docs/tasks/003.md 的共用合成樣本 T。檔案文字、逐列內容與對帳值分別照任務書手寫，不由程式互相推算。
/// 其他測試專案以連結方式使用這份檔案。
/// </summary>
internal static class SampleT
{
    public const int A = 1;
    public const int B = 2;
    public const int C = 3;

    private const string Header = "#Fields: date time cs-uri-stem sc-status time-taken sc-bytes cs-bytes\n";

    /// <summary>來源 ID、檔名、歸屬與完整內容，依匯入順序排列。</summary>
    public static readonly IReadOnlyList<(int Id, string Name, SourceAttribution Attribution, string Text)> Files =
    [
        (A, "A.log", new("正式", "WEB01", "商城", HostEvidence.Manual), Header + """
            2026-08-01 10:00:00 /pay 200 0 100 10
            2026-08-01 10:01:00 /pay 503 900 200 20
            2026-08-01 10:01:59.9999999 /pay 200 100 - 0
            2026-08-01 10:03:00 /cart 404 - 0 -
            2026-08-01 10:01:30 /pay 500 bad 9 9

            """.ReplaceLineEndings("\n")),
        (B, "B.log", new("正式", "WEB02", "商城", HostEvidence.Manual), Header + """
            2026-08-01 10:01:00 /pay 500 300 400 40
            2026-08-01 10:01:15 /pay - - 100 10
            2026-08-01 10:02:00 /cart 200 200 500 50

            """.ReplaceLineEndings("\n")),
        (C, "C.log", new("測試", "WEB01", "商城", HostEvidence.Manual), Header + """
            - - /pay 502 800 600 60

            """.ReplaceLineEndings("\n")),
    ];

    /// <summary>A 第 6 行是唯一的解析問題，不計入請求。</summary>
    public static readonly (int Source, long Line, string Field) Issue = (A, 6, "time-taken");

    public static readonly IReadOnlyList<SampleRow> Rows =
    [
        new(A, 2, "10:00:00", "/pay", 200, 0, 100, 10),
        new(A, 3, "10:01:00", "/pay", 503, 900, 200, 20),
        new(A, 4, "10:01:59.9999999", "/pay", 200, 100, null, 0),
        new(A, 5, "10:03:00", "/cart", 404, null, 0, null),
        new(B, 2, "10:01:00", "/pay", 500, 300, 400, 40),
        new(B, 3, "10:01:15", "/pay", null, null, 100, 10),
        new(B, 4, "10:02:00", "/cart", 200, 200, 500, 50),
        new(C, 2, null, "/pay", 502, 800, 600, 60),
    ];

    /// <summary>四個分鐘桶的筆數。另有 C 第 2 行缺時，不入圖。</summary>
    public static readonly IReadOnlyList<(string Start, long Requests)> Minutes =
        [("10:00:00", 1), ("10:01:00", 4), ("10:02:00", 1), ("10:03:00", 1)];

    public const long MissingTime = 1;

    public static readonly SampleTotals All = new(8, 3, 7, 8, 900, 6, 1900, 7, 190, 7);
    public static readonly SampleTotals Timed = new(7, 2, 6, 7, 900, 5, 1300, 6, 130, 6);
    public static readonly SampleTotals SecondMinute = new(4, 2, 3, 4, 900, 3, 700, 3, 70, 4);
    public static readonly SampleTotals SecondMinuteWeb01 = new(2, 1, 2, 2, 900, 2, 200, 1, 20, 2);
    public static readonly SampleTotals SecondMinuteWeb02 = new(2, 1, 1, 2, 300, 1, 500, 2, 50, 2);

    /// <summary>只看 5xx 時，基準仍為四筆與 2/3。</summary>
    public static readonly SampleTotals SecondMinuteErrors = new(4, 2, 3, 2, 900, 2, 600, 2, 60, 2);

    /// <summary>2026-08-01 當天的 UTC ticks。</summary>
    public static long At(string time) =>
        new DateTime(new DateOnly(2026, 8, 1), TimeOnly.ParseExact(time, "HH:mm:ss.FFFFFFF"), DateTimeKind.Utc).Ticks;

    /// <summary>已發布的工作階段摘要。</summary>
    public static SessionSummary Session(SessionId id) => new(id,
    [
        new(A, "A.log", Files[0].Attribution, 4, 1),
        new(B, "B.log", Files[1].Attribution, 3, 0),
        new(C, "C.log", Files[2].Attribution, 1, 0),
    ]);

    /// <summary>寫出三個合成檔，傳回依匯入順序排列的路徑。</summary>
    public static IReadOnlyList<string> Write(string directory)
    {
        Directory.CreateDirectory(directory);
        var paths = new List<string>();
        foreach (var file in Files)
        {
            paths.Add(Path.Combine(directory, file.Name));
            File.WriteAllText(paths[^1], file.Text);
        }

        return paths;
    }
}
