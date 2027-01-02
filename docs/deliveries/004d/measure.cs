#:project ../../../src/Clio.GeoIp/Clio.GeoIp.csproj
#:project ../../../tests/Clio.GeoIp.Tests/Clio.GeoIp.Tests.csproj
// 004D 量測：合成資料庫的啟用、查詢耗時與記憶體。全部使用虛構位置，不連外。
// 分兩次執行，避免產生資料庫的過程影響記憶體數字：
// dotnet run -c Release docs/deliveries/004d/measure.cs -- create geo.mmdb
// dotnet run -c Release docs/deliveries/004d/measure.cs -- geo.mmdb
using System.Diagnostics;
using System.Net;
using Clio.Application;
using Clio.GeoIp;
using Clio.GeoIp.Tests;

if (args is ["create", var target])
{
    // 11.0.0.0 至 99.255.255.255 的每個 /24，共用 5 萬筆不同的地區。
    var writer = new MmdbWriter();
    for (var network = 0; network < 89 * 65536; network++)
    {
        var place = network % 50_000;
        var address = $"{11 + network / 65536}.{network / 256 % 256}.{network % 256}.0/24";
        if (network < 50_000)
        {
            writer.Place(address, "AA", "Country A", $"Region {place}");
        }
        else
        {
            writer.Add(address, $"AA|Country A|Region {place}", "");
        }
    }

    File.WriteAllBytes(target, writer.ToArray());
    return;
}

var path = args[0];
const int Lookups = 200_000;
var random = new Random(4);
var origins = Enumerable.Range(0, Lookups).Select(_ => ClientOrigin.Direct(new IPAddress(
    [(byte)random.Next(11, 100), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)]))).ToArray();
var process = Process.GetCurrentProcess();
await using var locator = new MmdbLocator();

// 先啟用並停用一次，排除載入程式與 JIT 的記憶體。
await locator.OpenAsync(path, default);
await LookUpAsync();
await locator.CloseAsync();
var before = Memory();

var watch = Stopwatch.StartNew();
var result = await locator.OpenAsync(path, default);
Console.WriteLine($"啟用 {watch.Elapsed.TotalMilliseconds:F0} ms，{result.Database?.Type ?? result.Failure.ToString()}，檔案 {new FileInfo(path).Length / 1048576.0:F1} MB");
for (var run = 0; run < 3; run++)
{
    watch.Restart();
    var found = await LookUpAsync();
    Console.WriteLine($"查詢平均 {watch.Elapsed.TotalMicroseconds / Lookups:F2} µs，命中 {100.0 * found / Lookups:F0}%");
}

Console.WriteLine($"使用中的記憶體增加 {(Memory() - before) / 1048576.0:F0} MB");
await locator.CloseAsync();
Console.WriteLine($"停用後增加 {(Memory() - before) / 1048576.0:F0} MB");

async Task<int> LookUpAsync()
{
    var found = 0;
    foreach (var origin in origins)
    {
        found += (await locator.LocateAsync(origin, default)).State == GeoState.Found ? 1 : 0;
    }

    return found;
}

long Memory()
{
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    GC.WaitForPendingFinalizers();
    process.Refresh();
    return process.WorkingSet64;
}
