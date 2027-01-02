// 005B 與 005C 的耗時與記憶體量測，不屬於自動測試。
// 執行：dotnet run -c Release docs/deliveries/005b/measure.cs -- <筆數> <輸出資料夾> [格式，預設 csv json xlsx]，再以 verify.py 逐列對帳。
#:project ../../../src/Clio.Storage/Clio.Storage.csproj
#:project ../../../src/Clio.Export/Clio.Export.csproj
#:property PublishAot=false

using System.Diagnostics;
using System.Net;
using Clio.Application;
using Clio.Export;
using Clio.Storage;

if (args.Length < 2 || !int.TryParse(args[0], out var total) || total < 8)
{
    Console.Error.WriteLine("用法：<筆數，至少 8> <輸出資料夾> [csv|json|xlsx]...");
    return 1;
}

var output = Directory.CreateDirectory(args[1]).FullName;
var root = Path.Combine(Path.GetTempPath(), $"clio-measure-{Guid.NewGuid():N}");
var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);
await using (var store = new DuckDbSessionStore(root))
{
    // 8 個來源各自涵蓋同一天，依序匯入。來源 s 的第 k 筆為第 n = k × 8 + s 筆，1% 缺時。
    LogSource[] sources = [.. Enumerable.Range(0, 8).Select(i =>
        new LogSource(i + 1, i, $"{i}.log", "", "", new("P", $"WEB{i % 4}", $"S{i}", HostEvidence.Manual)))];
    SessionSummary session;
    await using (var writer = await store.BeginAsync(sources, default))
    {
        for (var source = 0; source < 8; source++)
        {
            foreach (var batch in Enumerable.Range(0, (total - source + 7) / 8).Chunk(20_000))
            {
                await writer.WriteAsync([.. batch.Select(k => Row(writer.Id, source, k))], [], default);
            }
        }

        session = await writer.CompleteAsync(new Dictionary<int, SourceAttribution>(), default);
    }

    var scope = ExportScope.Requests(session.Id, SourceScope.All);
    var formats = args.Length > 2 ? args[2..].Select(a => Enum.Parse<ExportFormat>(a, ignoreCase: true)) : Enum.GetValues<ExportFormat>();
    foreach (var format in formats)
    {
        ExportRequest.TryCreate(scope, scope.AvailableColumns.Select(c => c.Field), format, out var request, out _);
        var path = Path.Combine(output, $"{total}.{format.ToString().ToLowerInvariant()}");
        ExportDestination.TryCreate(path, true, [root], out var destination, out _);
        GC.Collect();
        var before = GC.GetTotalMemory(true);
        long heap = 0, process = 0;
        using var timer = new Timer(_ =>
        {
            heap = Math.Max(heap, GC.GetTotalMemory(false));
            process = Math.Max(process, Environment.WorkingSet);
        }, null, 0, 10);
        var watch = Stopwatch.StartNew();
        var outcome = await new ExportService(store).ExportAsync(request!, destination!, new Progress<ExportProgress>(), default);
        var elapsed = watch.Elapsed.TotalSeconds;
        Console.WriteLine($"{total:N0} 筆 {format}：{elapsed:F1} 秒，{new FileInfo(path).Length / 1048576.0:F0} MB，"
            + $"受控堆積峰值增加 {(heap - before) / 1048576} MB，程序峰值 {process / 1048576} MB，{outcome}");
    }
}

Directory.Delete(root);
return 0;

RequestDetail Row(SessionId id, int source, int k)
{
    var n = k * 8L + source;
    DateTimeOffset? time = n % 100 == 7 ? null : start.AddTicks(n / 3 * 10_000);
    return new(
        new(new(id, source + 1, k + 2), time, "GET", $"/api/orders/{n % 20_000}{(n % 7 == 0 ? "/中文😀" : "")}", n % 50 == 0 ? 500 : 200, n % 20 == 0 ? null : n % 1000),
        0, 0, null, n * 1_000_003, n % 700, [new("cs-method", "GET")])
    {
        Context = new(ClientOrigin.Direct(IPAddress.Parse($"192.0.2.{n % 250}"))) { Device = DeviceInfo.Known("Chrome", "Windows", DeviceKind.Desktop) },
    };
}
