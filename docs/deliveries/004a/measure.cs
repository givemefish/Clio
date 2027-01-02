#:project ../../../src/Clio.Import/Clio.Import.csproj
#:project ../../../src/Clio.Storage/Clio.Storage.csproj
// 004A 匯入量測：50 萬筆合成資料，一半來自可信對端，連續匯入 5 次。
// dotnet run --no-cache -c Release docs/deliveries/004a/measure.cs
using System.Diagnostics;
using Clio.Application;
using Clio.Import;
using Clio.Storage;

const int Rows = 500_000;
var root = Directory.CreateTempSubdirectory("clio-measure").FullName;
try
{
    var log = Path.Combine(root, "a.log");
    using (var writer = new StreamWriter(log))
    {
        writer.WriteLine("#Fields: date time c-ip X-Forwarded-For cs(User-Agent) cs(Referer) cs-method cs-uri-stem sc-status time-taken");
        for (var i = 0; i < Rows; i++)
        {
            var peer = i % 2 == 0 ? "10.0.0.2" : $"192.0.2.{i % 250}";
            writer.WriteLine($"2026-08-01 06:{i / 60 % 60:00}:{i % 60:00} {peer} 198.51.100.{i % 250},+10.0.0.1 "
                + $"Mozilla/5.0+(Windows+NT+10.0) https://example.test/a GET /item/{i % 1000} 200 {i % 500}");
        }
    }

    var rules = new JsonSourceRuleStore(Path.Combine(root, "rules.json"));
    for (var run = 0; run < 5; run++)
    {
        var sessions = Path.Combine(root, $"sessions{run}");
        await using var store = new DuckDbSessionStore(sessions);
        var preparation = await new SourcePreparer(rules).PrepareAsync(new([log]), default);
        var request = new ImportRequest(preparation.Sources, [])
        {
            ProxySettings = ProxySettings.TryCreate(["10.0.0.0/8"], ["X-Forwarded-For"]).Settings!,
        };
        var watch = Stopwatch.StartNew();
        var outcome = await new ImportService(store, rules).ImportAsync(request, new NoProgress(), default);
        watch.Stop();
        if (outcome is not ImportOutcome.Completed)
        {
            throw new InvalidOperationException(outcome.ToString());
        }

        var size = new DirectoryInfo(sessions).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        Console.WriteLine($"{watch.ElapsedMilliseconds} ms, {size / 1048576.0:F1} MB");
    }
}
finally
{
    Directory.Delete(root, recursive: true);
}

internal sealed class NoProgress : IProgress<ImportProgress>
{
    public void Report(ImportProgress value)
    {
    }
}
