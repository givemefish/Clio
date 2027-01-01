using Clio.Application;
using Clio.Storage.Tests;

namespace Clio.Import.Tests;

/// <summary>合成的 W3C 文字。Clio.Desktop.Tests 也使用這份檔案。</summary>
internal static class SampleLogs
{
    /// <summary>docs/tasks/001-w3c-parser.md 的 A.log。</summary>
    public const string A = """
        #Version: 1.0
        #Fields: date time cs-uri-stem sc-status time-taken sc-bytes
        2026-08-01 14:00:00 /orders 200 0 4294967296
        #Fields: sc-status cs-uri-stem time-taken x-trace
        503 /orders - t-7
        500 /broken
        200 /health 8 t-9
        """;

    /// <summary>docs/tasks/001-w3c-parser.md 的 B.log。</summary>
    public const string B = """
        404 /orphan 1 t-0
        #Fields: cs-uri-stem sc-status time-taken
        /cart 500 bad
        /cart 500 12
        """;

    /// <summary>不可出現在畫面、診斷或暫存的唯一測試字串。</summary>
    public const string Secret = "SECRET-7f3a";

    /// <summary>第 2 行為請求，第 3 至 5 行依序為欄數、數值與日期錯誤，第 7 行缺少有效定義。敏感值遍布各行。</summary>
    public const string Sensitive = $"""
        #Fields: date time cs-method cs-uri-stem cs-uri-query cs(Cookie) cs(Authorization) cs-username x-custom sc-status time-taken
        2026-08-01 06:00:00 GET /a%20b/%2e {Secret}=1 id={Secret} Bearer+{Secret} {Secret} {Secret} 401 5
        {Secret} {Secret}
        2026-08-01 06:00:01 GET /number {Secret} {Secret} {Secret} {Secret} {Secret} 200 {Secret}
        {Secret} 06:00:02 GET /date {Secret} {Secret} {Secret} {Secret} {Secret} 200 5
        #Fields:
        {Secret} /orphan
        """;

    /// <summary>
    /// 依 <see cref="SampleData"/> 的預期結果還原成文字，行號一致。
    /// 主機依據為 s-computername 或 IP 對照時附上所需欄位，其餘由呼叫端以資料夾、規則或手動值提供。
    /// </summary>
    public static string Text(SampleFile file)
    {
        var requests = file.Requests.ToDictionary(r => r.Summary.Key.LineNumber, r => r.Summary);
        var issues = file.Issues.ToDictionary(i => i.Key.LineNumber, i => i.Kind);
        var timed = file.Requests[0].Summary.TimeUtc is not null;
        var fields = requests.Keys.Min() - 1;
        var (names, values) = file.Source.Attribution switch
        {
            { Evidence: HostEvidence.ComputerName } a => (" s-computername s-sitename", $" {a.Host} {a.Site}"),
            { Evidence: HostEvidence.ServerIpMap } => (" s-ip", $" {ServerIp}"),
            _ => ("", ""),
        };
        return string.Join('\n', Enumerable.Range(1, (int)requests.Keys.Union(issues.Keys).Max()).Select(line =>
            line == fields ? $"#Fields: {(timed ? "date time " : "")}cs-method cs-uri-stem sc-status time-taken{names}"
            : requests.TryGetValue(line, out var r)
                ? $"{(timed ? $"{r.TimeUtc:yyyy-MM-dd HH:mm:ss} " : "")}{r.Method} {r.UriStem} {r.Status} {r.TimeTakenMilliseconds?.ToString() ?? "-"}{values}"
            : !issues.TryGetValue(line, out var kind) ? "#Software: synthetic"
            : kind == IssueKind.InvalidNumber ? $"2026-08-01 06:32:30 GET /broken 200 bad{values}"
            : "broken"));
    }

    /// <summary>主機依據為 IP 對照的來源所用的 <c>s-ip</c>。</summary>
    public const string ServerIp = "192.0.2.10";
}
