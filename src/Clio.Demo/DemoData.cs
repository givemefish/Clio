using Clio.Application;

namespace Clio.Demo;

/// <param name="Folder">所在資料夾。空字串代表直接位於選取的資料夾。</param>
/// <param name="Attribution">開啟自動辨識時的推估結果。</param>
internal sealed record DemoFile(
    string Folder, string Name, SourceAttribution Attribution, IReadOnlyList<RequestDetail> Requests, IReadOnlyList<IssueSummary> Issues)
{
    public string Path => Folder.Length == 0 ? Name : $@"{Folder}\{Name}";
}

/// <summary>手寫的預期結果，不經過解析器。</summary>
internal static class DemoData
{
    private const string DailyLog = "u_ex260801.log";

    private static readonly Lazy<Dictionary<string, (DemoScenario Scenario, DemoFile File)>> ByFullPath = new(() =>
    {
        var files = new Dictionary<string, (DemoScenario, DemoFile)>(StringComparer.OrdinalIgnoreCase);
        foreach (var scenario in Enum.GetValues<DemoScenario>())
        {
            foreach (var file in Files(scenario))
            {
                files.TryAdd(FullPath(scenario, file), (scenario, file));
            }
        }

        return files;
    });

    private static readonly HashSet<string> VisibleFields =
    [
        "date", "time", "cs-method", "cs-uri-stem", "sc-status", "sc-substatus",
        "sc-win32-status", "sc-bytes", "cs-bytes", "time-taken", "c-ip",
    ];

    public static IReadOnlyList<DemoFile> Files(DemoScenario scenario) => scenario switch
    {
        DemoScenario.MultiHost => MultiHost(),
        DemoScenario.SingleHost => [.. MultiHost().Take(3)],
        DemoScenario.SingleFile => [.. MultiHost().Take(1)],
        DemoScenario.Variants => Variants(),
        DemoScenario.Empty => [Unassigned("Empty.log", [], [])],
        DemoScenario.IssuesOnly => [Unassigned("Broken.log", [], [
            Issue(1, IssueKind.MissingFieldsDirective),
            Issue(3, IssueKind.InvalidDateTime, "date"),
        ])],
        DemoScenario.Paging => [Unassigned("Paging.log", [.. Enumerable.Range(1, 401).Select(n => Request(
            n + 1, null, $"/item/{n}", 200, null, ("sc-status", "200"), ("cs-uri-stem", $"/item/{n}")))], [])],
        _ => Samples(),
    };

    /// <summary>虛構的完整路徑，只作為識別，不會開啟。</summary>
    public static string FullPath(DemoScenario scenario, DemoFile file) =>
        file.Path.StartsWith(@"\\", StringComparison.Ordinal) ? file.Path : $@"C:\Demo\{scenario}\{file.Path}";

    public static bool TryFind(string fullPath, out (DemoScenario Scenario, DemoFile File) found) =>
        ByFullPath.Value.TryGetValue(fullPath, out found);

    private static DemoFile[] Samples() =>
    [
        Unassigned("A.log",
        [
            Request(3, new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero), "/orders", 200, 0,
                ("date", "2026-08-01"), ("time", "14:00:00"), ("cs-uri-stem", "/orders"),
                ("sc-status", "200"), ("time-taken", "0"), ("sc-bytes", "4294967296")) with { BytesSent = 4294967296 },
            Request(5, null, "/orders", 503, null,
                ("sc-status", "503"), ("cs-uri-stem", "/orders"), ("time-taken", "-"), ("x-trace", "t-7")),
            Request(7, null, "/health", 200, 8,
                ("sc-status", "200"), ("cs-uri-stem", "/health"), ("time-taken", "8"), ("x-trace", "t-9")),
        ],
        [Issue(6, IssueKind.FieldCountMismatch)]),
        Unassigned("B.log",
        [
            Request(4, null, "/cart", 500, 12,
                ("cs-uri-stem", "/cart"), ("sc-status", "500"), ("time-taken", "12")),
        ],
        [
            Issue(1, IssueKind.MissingFieldsDirective),
            Issue(3, IssueKind.InvalidNumber, "time-taken"),
        ]),
    ];

    /// <summary>docs/tasks/002.md 的資料 M，順序固定。</summary>
    private static DemoFile[] MultiHost() =>
    [
        new(@"Logs\Production\WEB01\W3SVC1", DailyLog, new("Production", "WEB01", "W3SVC1", HostEvidence.ComputerName),
        [
            Traffic(5, 4, "GET", "/api/orders", 200, 31, 4),
            Traffic(6, 10, "GET", "/api/orders/1042", 200, 35, 4),
            Traffic(7, 22, "GET", "/health", 200, 0, 4),
            Traffic(9, 34, "GET", "/api/cart", 200, 61, 4),
        ],
        [Issue(8, IssueKind.InvalidNumber, "time-taken")]),
        new(@"Logs\Production\WEB01\W3SVC1", "u_ex260801_x.log", new("Production", "WEB01", "W3SVC1", HostEvidence.FolderRule),
        [
            Traffic(5, 16, "POST", "/api/login", 302, 76, 14),
            Traffic(6, 25, "GET", "/api/cart", 200, 21, 14),
        ],
        []),
        new(@"\\WEB01\Logs\W3SVC2", DailyLog, new("Production", "WEB01", "W3SVC2", HostEvidence.UncServer),
        [
            Traffic(4, 13, "GET", "/images/bag.svg", 404, 6, 24),
            Traffic(5, 31, "GET", "/api/items", 200, 42, 24),
        ],
        []),
        new(@"Logs\Production\WEB02\W3SVC1", DailyLog, new("Production", "WEB02", "W3SVC1", HostEvidence.ServerIpMap),
        [
            Traffic(5, 6, "GET", "/api/cart", 200, 11, 34),
            Traffic(6, 9, "POST", "/api/orders", 200, 75, 34),
            Traffic(8, 30, "GET", "/api/items", 200, 16, 34),
        ],
        [Issue(7, IssueKind.FieldCountMismatch)]),
        new(@"Logs\Production\WEB03\W3SVC1", DailyLog, new("Production", "WEB03", "W3SVC1", HostEvidence.ComputerName),
        [
            Traffic(5, 7, "GET", "/api/profile", 200, 18, 44),
            Traffic(7, 10, "POST", "/api/orders", 500, 1824, 44),
            Traffic(8, 19, "GET", "/api/products", 200, 119, 44),
            Traffic(9, 28, "POST", "/api/orders", 503, null, 44),
        ],
        [Issue(6, IssueKind.FieldCountMismatch)]),
        new(@"Logs\Staging\UAT01\W3SVC1", DailyLog, new("Staging", "UAT01", "W3SVC1", HostEvidence.FolderRule),
        [
            Traffic(5, 8, "GET", "/health", 200, 15, 54),
            Traffic(6, 20, "GET", "/api/test", 200, 18, 54),
        ],
        []),
        Unassigned("backup.log",
            [Request(3, null, "/backup", 200, null, ("cs-method", "GET"), ("cs-uri-stem", "/backup"), ("sc-status", "200"))],
            [Issue(1, IssueKind.MissingFieldsDirective)]),
    ];

    private static DemoFile[] Variants() =>
    [
        new(@"Logs\Production\WEB01\W3SVC1", DailyLog, new("Production", "WEB01", "W3SVC1", HostEvidence.ComputerName),
            [Traffic(5, 1, "GET", "/production", 200, 10, 4)], []),
        new(@"Archive\Production\WEB01\W3SVC1", DailyLog, new("Production", "web01", "W3SVC1", HostEvidence.ComputerName),
            [Traffic(5, 2, "GET", "/archive", 200, 20, 4)], []),
        new(@"Logs\Staging\WEB01\W3SVC1", DailyLog, new("Staging", "WEB01", "W3SVC1", HostEvidence.ComputerName),
            [Traffic(5, 3, "GET", "/staging", 200, 30, 4)], []),
        new(@"Logs\Production\Mixed", DailyLog, new("Production", null, null, HostEvidence.None, HasConflict: true),
            [Traffic(5, 4, "GET", "/mixed", 200, 40, 4)], []),
    ];

    private static DemoFile Unassigned(string name, IReadOnlyList<RequestDetail> requests, IReadOnlyList<IssueSummary> issues) =>
        new("", name, SourceAttribution.Unknown, requests, issues);

    /// <summary>2026-08-01 06:32 UTC 的一筆完整請求。</summary>
    private static RequestDetail Traffic(
        long line, int second, string method, string path, int status, long? timeTaken, int client)
    {
        var ip = $"192.0.2.{client}";
        var request = Request(line, new DateTimeOffset(2026, 8, 1, 6, 32, second, TimeSpan.Zero), path, status, timeTaken,
            ("date", "2026-08-01"), ("time", $"06:32:{second:00}"), ("cs-method", method), ("cs-uri-stem", path),
            ("cs-uri-query", "demo=1"), ("sc-status", $"{status}"), ("sc-substatus", "0"), ("sc-win32-status", "0"),
            ("time-taken", timeTaken?.ToString() ?? "-"), ("c-ip", ip));
        return request with { SubStatus = 0, Win32Status = 0, ClientIp = ip };
    }

    // 工作階段與來源 ID 在匯入時才填入。
    private static RequestDetail Request(
        long line, DateTimeOffset? time, string path, int status, long? timeTaken, params (string Name, string Value)[] fields) =>
        new(new RequestSummary(new EntryKey(default, 0, line), time,
                fields.FirstOrDefault(f => f.Name == "cs-method").Value, path, status, timeTaken),
            null, null, null, null, null,
            [.. fields.Select(f => new RawField(f.Name, f.Value == "-" || VisibleFields.Contains(f.Name) ? f.Value : null))]);

    private static IssueSummary Issue(long line, IssueKind kind, string? field = null) =>
        new(new EntryKey(default, 0, line), kind, field);
}
