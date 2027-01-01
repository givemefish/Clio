using Clio.Application;

namespace Clio.Demo;

internal sealed record DemoFile(string Name, IReadOnlyList<RequestDetail> Requests, IReadOnlyList<IssueSummary> Issues);

/// <summary>手寫的預期結果，不經過解析器。</summary>
internal static class DemoData
{
    private static readonly HashSet<string> VisibleFields =
    [
        "date", "time", "cs-method", "cs-uri-stem", "sc-status", "sc-substatus",
        "sc-win32-status", "sc-bytes", "cs-bytes", "time-taken", "c-ip",
    ];

    public static IReadOnlyList<DemoFile> Files(DemoScenario scenario) => scenario switch
    {
        DemoScenario.Empty => [new("Empty.log", [], [])],
        DemoScenario.IssuesOnly => [new("Broken.log", [], [
            Issue(1, IssueKind.MissingFieldsDirective),
            Issue(3, IssueKind.InvalidDateTime, "date"),
        ])],
        DemoScenario.Paging => [new("Paging.log", [.. Enumerable.Range(1, 401).Select(n => Request(
            n + 1, null, $"/item/{n}", 200, null, ("sc-status", "200"), ("cs-uri-stem", $"/item/{n}")))], [])],
        _ => [A, B],
    };

    private static DemoFile A => new("A.log",
    [
        Request(3, new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), "/orders", 200, 0,
            ("date", "2026-08-01"), ("time", "14:00:00"), ("cs-uri-stem", "/orders"),
            ("sc-status", "200"), ("time-taken", "0"), ("sc-bytes", "4294967296")) with { BytesSent = 4294967296 },
        Request(5, null, "/orders", 503, null,
            ("sc-status", "503"), ("cs-uri-stem", "/orders"), ("time-taken", "-"), ("x-trace", "t-7")),
        Request(7, null, "/health", 200, 8,
            ("sc-status", "200"), ("cs-uri-stem", "/health"), ("time-taken", "8"), ("x-trace", "t-9")),
    ],
    [Issue(6, IssueKind.FieldCountMismatch)]);

    private static DemoFile B => new("B.log",
    [
        Request(4, null, "/cart", 500, 12,
            ("cs-uri-stem", "/cart"), ("sc-status", "500"), ("time-taken", "12")),
    ],
    [
        Issue(1, IssueKind.MissingFieldsDirective),
        Issue(3, IssueKind.InvalidNumber, "time-taken"),
    ]);

    // 工作階段與來源 ID 在匯入時才填入。
    private static RequestDetail Request(
        long line, DateTimeOffset? time, string path, int status, long? timeTaken, params (string Name, string Value)[] fields) =>
        new(new RequestSummary(new EntryKey(default, 0, line), time, null, path, status, timeTaken),
            null, null, null, null, null,
            [.. fields.Select(f => new RawField(f.Name, f.Value == "-" || VisibleFields.Contains(f.Name) ? f.Value : null))]);

    private static IssueSummary Issue(long line, IssueKind kind, string? field = null) =>
        new(new EntryKey(default, 0, line), kind, field);
}
