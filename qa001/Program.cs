using System.Text;
using Clio.W3c;
using static Clio.W3c.W3cParseErrorKind;

var parser = new W3cLogParser();
int failures = 0;
void Verify(string label, bool ok)
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}");
}
async Task<W3cParseResult[]> Parse(string text, string source = "probe")
{
    using var data = new MemoryStream(Encoding.UTF8.GetBytes(text));
    return await parser.ParseAsync(data, source).ToArrayAsync();
}
if (args.Length > 0)
{
    var entries = new List<W3cLogEntry>();
    int errors = 0;
    foreach (string path in args)
    {
        await foreach (var result in parser.ParseFileAsync(path))
        {
            if (result is W3cLogEntry e) entries.Add(e);
            else errors++;
        }
    }
    Console.WriteLine($"Synthetic W3C rows={entries.Count}, errors={errors}");
    Verify("Synthetic W3C 200 and 404, UTC, source and line",
        errors == 0 && entries.Any(e => e.GetValue("cs-uri-stem")=="/clio-ok.txt" && e.Status == 200) &&
        entries.Any(e => e.GetValue("cs-uri-stem")=="/clio-missing.txt" && e.Status == 404) &&
        entries.All(e => e.LineNumber > 1 && args.Contains(e.Source) && e.Timestamp?.Offset == TimeSpan.Zero));
    return failures;
}
var spec = File.ReadAllText("docs/tasks/001-w3c-parser.md").Replace("\r\n", "\n");
var parts = spec.Split(new string((char)96, 3));
var a = await Parse(parts[1][5..].TrimEnd('\n'), "A.log");
var b = await Parse(parts[3][5..].TrimEnd('\n'), "B.log");
Verify("A 3/5/6/7 and B 1/3/4, total 4 valid 3 invalid",
    a is [W3cLogEntry {LineNumber:3, Status:200, TimeTakenMilliseconds:0,BytesSent:4294967296} first,
        W3cLogEntry {LineNumber:5, Status:503, TimeTakenMilliseconds:null,BytesSent:null} second,
        W3cParseError {LineNumber:6,Kind:FieldCountMismatch},W3cLogEntry {LineNumber:7,Status:200,TimeTakenMilliseconds:8}] &&
    first.Timestamp == new DateTimeOffset(2026,8,1,14,0,0,TimeSpan.Zero) && second.GetRawValue("x-trace")=="t-7" &&
    b is [W3cParseError {LineNumber:1,Kind:MissingFieldsDirective},W3cParseError {LineNumber:3,Kind:InvalidNumber},W3cLogEntry {LineNumber:4,Status:500,TimeTakenMilliseconds:12}] &&
    a.All(row => row.Source == "A.log") && b.All(row => row.Source == "B.log"));
Verify("BOM, blank, reordered, custom UTF8, no final LF, win32, zero, dash",
    await Parse("\uFEFF#Fields: time-taken sc-win32-status x-name sc-bytes cs-bytes\n\n#V\n0 4294967295 測試%20 - 6000000001")
    is [W3cLogEntry {LineNumber:4, Win32Status:4294967295, TimeTakenMilliseconds:0,BytesSent:null,BytesReceived:6000000001} row] && row.GetRawValue("x-name")=="測試%20");
Verify("duplicate and empty directives drop old map and recover",
    await Parse("#Fields: x\n#Fields: x X\n1\n#Fields:\n2\n#Fields: sc-status\n200")
    is [W3cParseError {Kind:InvalidFieldsDirective}, W3cParseError {Kind:MissingFieldsDirective},W3cParseError {Kind:InvalidFieldsDirective},W3cParseError {Kind:MissingFieldsDirective},W3cLogEntry {Status:200}]);
var big = new string('a',1048576);
Verify("exact max, too long then recovery",await Parse($"#Fields: x\n{big}\r\n{big}b\nok") is [W3cLogEntry,W3cParseError {Kind:LineTooLong},W3cLogEntry {LineNumber:4}]);
Verify("invalid date then partial timestamp",await Parse("#Fields: date time\n2026-02-29 12:00:00\n#Fields: date\n2024-02-29") is [W3cParseError {Kind:InvalidDateTime},W3cLogEntry {Timestamp:null}]);
Verify("one diagnostic per row in validation order, values hidden",await Parse("#Fields: time-taken sc-status\nprivate secret") is [W3cParseError {FieldName:"sc-status"} err] && !err.ToString().Contains("secret") && !err.ToString().Contains("private"));
Verify("ASCII space runs, no TAB or quoted space syntax", await Parse("#Fields: x sc-status\na   201\na\t201\n\"a b\" 201") is [W3cLogEntry {Status:201},W3cParseError {Kind:FieldCountMismatch},W3cParseError {Kind:FieldCountMismatch}]);
Verify("interior CR preserved, physical lines stable", await Parse("#Fields: x\none\rtwo\r\nthree") is [W3cLogEntry x,W3cLogEntry {LineNumber:3}] && x.GetRawValue("x")=="one\rtwo");
using var stream = new MemoryStream(Encoding.UTF8.GetBytes("#Fields: x\nfirst\nsecond\n"+big));
using var cancel = new CancellationTokenSource();
await using (var it = parser.ParseAsync(stream, "stream").GetAsyncEnumerator(cancel.Token))
{
    Verify("stream before EOF", await it.MoveNextAsync() && stream.Position < stream.Length);
    cancel.Cancel();
    try { await it.MoveNextAsync(); Verify("early cancellation",false); }
    catch (OperationCanceledException) { Verify("early cancellation",true); }
}
Verify("caller stream remains open",stream.CanRead);
var cr = (W3cLogEntry)(await Parse("#Fields: x-trace\nabc\r"))[0];
Console.WriteLine($"EOF raw length={cr.GetRawValue("x-trace")?.Length}");
Verify("lone CR at EOF preserved",cr.GetRawValue("x-trace")=="abc\r");
var nul = await Parse("#Fields: time-taken\n12\0\n9");
Console.WriteLine($"NUL row type={nul[0].GetType().Name}, time={(nul[0] as W3cLogEntry)?.TimeTakenMilliseconds}, next={(nul[1] as W3cLogEntry)?.TimeTakenMilliseconds}");
Verify("trailing NUL rejected",nul is [W3cParseError {Kind:InvalidNumber},W3cLogEntry {TimeTakenMilliseconds:9}]);
return failures;
