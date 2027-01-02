// 產生供 Excel 實機檢查的合成檔案，不屬於自動測試。執行：dotnet run docs/deliveries/005c/sample.cs -- <輸出資料夾>
#:project ../../../src/Clio.Storage/Clio.Storage.csproj
#:project ../../../src/Clio.Export/Clio.Export.csproj
#:property PublishAot=false

using System.Net;
using Clio.Application;
using Clio.Export;
using Clio.Storage;

if (args.Length != 1)
{
    Console.Error.WriteLine("用法：<輸出資料夾>");
    return 1;
}

var output = Directory.CreateDirectory(args[0]).FullName;
var root = Path.Combine(Path.GetTempPath(), $"clio-sample-{Guid.NewGuid():N}");
string[] uris = ["=1+1", "+1", "-1", "@SUM(A1)", "=HYPERLINK(\"https://example.test\")", "/中文😀", "/a<b>&\"c\"", "/第一行\r\n第二行", "_x0041_", "  前後空白  "];
long?[] sizes = [0, null, 123_456_789_012, 999_999_999_999_999, 1_000_000_000_000_000, long.MaxValue];
await using (var store = new DuckDbSessionStore(root))
{
    // 一般內容 60 列。另一檔只選行號，共 1,048,580 列，會分成兩張工作表。
    await ExportAsync("clio-sample.xlsx", 60, scope => scope.AvailableColumns.Select(c => c.Field));
    await ExportAsync("clio-two-sheets.xlsx", 1_048_580, _ => [ExportField.LineNumber]);

    async Task ExportAsync(string name, int count, Func<ExportScope, IEnumerable<ExportField>> fields)
    {
        await using var writer = await store.BeginAsync(
            [new(1, 0, "合成.log", "", "", new("正式", "WEB01", "商城", HostEvidence.Manual))], default);
        foreach (var batch in Enumerable.Range(0, count).Chunk(20_000))
        {
            await writer.WriteAsync([.. batch.Select(n => Row(writer.Id, n))], [], default);
        }

        var session = await writer.CompleteAsync(new Dictionary<int, SourceAttribution>(), default);
        var scope = ExportScope.Requests(session.Id, SourceScope.All);
        ExportRequest.TryCreate(scope, fields(scope), ExportFormat.Xlsx, out var request, out _);
        ExportDestination.TryCreate(Path.Combine(output, name), true, [root], out var destination, out _);
        Console.WriteLine($"{name}：{await new ExportService(store).ExportAsync(request!, destination!, new Progress<ExportProgress>(), default)}");
    }
}

Directory.Delete(root);
return 0;

RequestDetail Row(SessionId id, int n) => new(
    new(new(id, 1, n + 2), n % 7 == 6 ? null : new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(n * 12_345_678L),
        "GET", uris[n % uris.Length], n % 5 == 0 ? 500 : 200, n % 4 == 0 ? null : n),
    0, 0, null, sizes[n % sizes.Length], n, [])
{
    Context = new(ClientOrigin.Direct(IPAddress.Parse($"192.0.2.{n % 250}"))),
};
