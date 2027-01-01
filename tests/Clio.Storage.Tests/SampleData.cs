using Clio.Application;

namespace Clio.Storage.Tests;

/// <summary>一個來源的手寫預期結果，不經過解析器。工作階段在寫入時才填入。</summary>
internal sealed record SampleFile(LogSource Source, IReadOnlyList<RequestDetail> Requests, IReadOnlyList<IssueSummary> Issues);

/// <summary>docs/tasks/002.md 的固定資料。</summary>
internal static class SampleData
{
    public const string Secret = "SECRET-7f3a";

    /// <summary>A.log 與 B.log。</summary>
    public static SampleFile[] AB() =>
    [
        File(1, "A.log", SourceAttribution.Unknown,
            [
                Request(1, 3, new(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), null, "/orders", 200, 0,
                    new("date", "2026-08-01"), new("time", "14:00:00"), new("cs-uri-stem", "/orders"),
                    new("sc-status", "200"), new("time-taken", "0"), new("sc-bytes", "4294967296")) with { BytesSent = 4294967296 },
                Request(1, 5, null, null, "/orders", 503, null,
                    new("sc-status", "503"), new("cs-uri-stem", "/orders"), new("time-taken", "-"), new("x-trace", null)),
                Request(1, 7, null, null, "/health", 200, 8,
                    new("sc-status", "200"), new("cs-uri-stem", "/health"), new("time-taken", "8"), new("x-trace", null)),
            ],
            [Issue(1, 6, IssueKind.FieldCountMismatch)]),
        File(2, "B.log", SourceAttribution.Unknown,
            [
                Request(2, 4, null, null, "/cart", 500, 12,
                    new("cs-uri-stem", "/cart"), new("sc-status", "500"), new("time-taken", "12")),
            ],
            [Issue(2, 1, IssueKind.MissingFieldsDirective), Issue(2, 3, IssueKind.InvalidNumber, "time-taken")]),
    ];

    /// <summary>單檔 401 筆，第 n 筆位於第 n + 1 行。</summary>
    public static SampleFile[] Paging() =>
    [
        File(1, "Paging.log", SourceAttribution.Unknown,
            [.. Enumerable.Range(1, 401).Select(n => Request(1, n + 1, null, null, $"/item/{n}", 200, null,
                new("sc-status", "200"), new("cs-uri-stem", $"/item/{n}")))], []),
    ];

    /// <summary>多主機合成資料 M，來源 ID 1–7 即 M1–M7。</summary>
    public static SampleFile[] M() =>
    [
        File(1, "u_ex260801.log", new("Production", "WEB01", "W3SVC1", HostEvidence.ComputerName),
            [
                Traffic(1, 5, 4, "GET", "/api/orders", 200, 31), Traffic(1, 6, 10, "GET", "/api/orders/1042", 200, 35),
                Traffic(1, 7, 22, "GET", "/health", 200, 0), Traffic(1, 9, 34, "GET", "/api/cart", 200, 61),
            ],
            [Issue(1, 8, IssueKind.InvalidNumber, "time-taken")]),
        File(2, "u_ex260801_x.log", new("Production", "WEB01", "W3SVC1", HostEvidence.FolderRule),
            [Traffic(2, 5, 16, "POST", "/api/login", 302, 76), Traffic(2, 6, 25, "GET", "/api/cart", 200, 21)], []),
        File(3, "u_ex260801.log", new("Production", "WEB01", "W3SVC2", HostEvidence.UncServer),
            [Traffic(3, 4, 13, "GET", "/images/bag.svg", 404, 6), Traffic(3, 5, 31, "GET", "/api/items", 200, 42)], []),
        File(4, "u_ex260801.log", new("Production", "WEB02", "W3SVC1", HostEvidence.ServerIpMap),
            [
                Traffic(4, 5, 6, "GET", "/api/cart", 200, 11), Traffic(4, 6, 9, "POST", "/api/orders", 200, 75),
                Traffic(4, 8, 30, "GET", "/api/items", 200, 16),
            ],
            [Issue(4, 7, IssueKind.FieldCountMismatch)]),
        File(5, "u_ex260801.log", new("Production", "WEB03", "W3SVC1", HostEvidence.ComputerName),
            [
                Traffic(5, 5, 7, "GET", "/api/profile", 200, 18), Traffic(5, 7, 10, "POST", "/api/orders", 500, 1824),
                Traffic(5, 8, 19, "GET", "/api/products", 200, 119), Traffic(5, 9, 28, "POST", "/api/orders", 503, null),
            ],
            [Issue(5, 6, IssueKind.FieldCountMismatch)]),
        File(6, "u_ex260801.log", new("Staging", "UAT01", "W3SVC1", HostEvidence.FolderRule),
            [Traffic(6, 5, 8, "GET", "/health", 200, 15), Traffic(6, 6, 20, "GET", "/api/test", 200, 18)], []),
        File(7, "backup.log", SourceAttribution.Unknown,
            [Request(7, 3, null, "GET", "/backup", 200, null)], [Issue(7, 1, IssueKind.MissingFieldsDirective)]),
    ];

    public static SampleFile File(
        int id, string name, SourceAttribution attribution, IReadOnlyList<RequestDetail> requests, IReadOnlyList<IssueSummary> issues) =>
        new(new(id, id - 1, name, $@"C:\{Secret}\{id}\{name}", $@"{Secret}\{id}\{name}", attribution), requests, issues);

    public static RequestDetail Request(
        int source, long line, DateTimeOffset? time, string? method, string path, int status, long? timeTaken, params RawField[] fields) =>
        new(new(new(default, source, line), time, method, path, status, timeTaken), null, null, null, null, null, fields);

    public static IssueSummary Issue(int source, long line, IssueKind kind, string? field = null) =>
        new(new(default, source, line), kind, field);

    private static RequestDetail Traffic(
        int source, long line, int second, string method, string path, int status, long? timeTaken) =>
        Request(source, line, new(2026, 8, 1, 6, 32, second, TimeSpan.Zero), method, path, status, timeTaken,
            new("cs-method", method), new("cs-uri-query", null));
}
