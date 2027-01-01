// 003B 的耗時量測，不屬於自動測試。執行：dotnet run -c Release docs/deliveries/003b/measure.cs -- [筆數]
#:project ../../../src/Clio.Storage/Clio.Storage.csproj
#:property PublishAot=false

using System.Diagnostics;
using Clio.Application;
using Clio.Storage;

const int SourceCount = 8;
const int UrlCount = 20_000;
const int GroupPageSize = 50;
const int MatchPageSize = 200;
var total = 1_000_000;
if (args.Length > 0 && (!int.TryParse(args[0], out total) || total < 1))
{
    Console.Error.WriteLine("筆數必須是正整數。");
    return 1;
}

var root = Path.Combine(Path.GetTempPath(), $"clio-measure-{Guid.NewGuid():N}");
var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

await using (var store = new DuckDbSessionStore(root))
{
    // 8 個來源、4 台主機、24 小時。約 2% 為 5xx、1% 缺時、1% 缺狀態、5% 缺耗時。前 1% 的 URL 占約 10% 的請求。
    LogSource[] sources = [.. Enumerable.Range(0, SourceCount).Select(i =>
        new LogSource(i + 1, i, $"{i}.log", "", "", new("P", $"WEB{i % 4}", $"S{i}", HostEvidence.Manual)))];
    var random = new Random(3);
    var watch = Stopwatch.StartNew();
    SessionSummary session;
    await using (var writer = await store.BeginAsync(sources, default))
    {
        foreach (var batch in Enumerable.Range(0, total).Chunk(20_000))
        {
            await writer.WriteAsync([.. batch.Select(n => Row(writer.Id, n))], [], default);
        }

        session = await writer.CompleteAsync(new Dictionary<int, SourceAttribution>(), default);
    }

    Console.WriteLine($"{total:N0} 筆，{SourceCount} 個來源，{UrlCount:N0} 條 URL，寫入 {watch.Elapsed.TotalSeconds:F1} 秒");

    var background = new AnalysisBackground(session.Id, SourceScope.All, UriFilter.Any);
    var all = new AnalysisCriteria(new(background, null), StatusFilter.Any);
    var hour = new UtcTickRange(start.AddHours(10).UtcTicks, start.AddHours(11).UtcTicks);
    var errors = new AnalysisCriteria(new(background, hour), StatusFilter.Class(5));
    // 末頁依實際總數計算，筆數較少時 URL 也不會全部出現。
    var urls = (await store.GetGroupsAsync(new(all, GroupDimension.Uri, GroupSort.ErrorRate, 1, 1), default)).TotalCount;
    var lastGroups = new GroupQuery(all, GroupDimension.Uri, GroupSort.ErrorRate, LastPage(urls, GroupPageSize), GroupPageSize);
    var lastMatches = new MatchQuery(all, LastPage(total, MatchPageSize), MatchPageSize);
    Console.WriteLine($"末頁：URL 分組第 {lastGroups.PageNumber} 頁 {(await store.GetGroupsAsync(lastGroups, default)).Items.Count} 組，"
        + $"符合請求第 {lastMatches.PageNumber} 頁 {(await store.GetMatchesAsync(lastMatches, default)).Items.Count} 筆");

    await Measure("摘要，不限", () => store.GetSummaryAsync(all, default));
    await Measure("摘要，1 小時與 5xx", () => store.GetSummaryAsync(errors, default));
    await Measure("趨勢，不限", () => store.GetTrendAsync(new(background, StatusFilter.Any), default));
    await Measure("URL 分組，5xx 數", () => store.GetGroupsAsync(new(all, GroupDimension.Uri, GroupSort.ServerErrors, 1, GroupPageSize), default));
    await Measure("URL 分組，比例，末頁", () => store.GetGroupsAsync(lastGroups, default));
    await Measure("主機分組", () => store.GetGroupsAsync(new(all, GroupDimension.Host, GroupSort.ServerErrors, 1, GroupPageSize), default));
    await Measure("符合請求首頁，1 小時與 5xx", () => store.GetMatchesAsync(new(errors, 1, MatchPageSize), default));
    await Measure("符合請求深頁，不限", () => store.GetMatchesAsync(lastMatches, default));

    using var cancellation = new CancellationTokenSource();
    var running = store.GetTrendAsync(new(background, StatusFilter.Any), cancellation.Token);
    await Task.Delay(20);
    watch.Restart();
    await cancellation.CancelAsync();
    try
    {
        await running;
        Console.WriteLine("取消趨勢查詢：取消前已完成");
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine($"取消趨勢查詢：{watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    RequestDetail Row(SessionId id, int n)
    {
        var url = random.Next(10) == 0 ? random.Next(UrlCount / 100) : random.Next(UrlCount);
        var chance = random.Next(100);
        int? status = chance < 2 ? 500 + random.Next(4) : chance < 3 ? null : chance < 10 ? 404 : 200;
        DateTimeOffset? time = random.Next(100) == 0 ? null : start.AddTicks(random.NextInt64(TimeSpan.TicksPerDay));
        return new(new(new(id, n % SourceCount + 1, n + 1), time, "GET", $"/item/{url}", status, random.Next(20) == 0 ? null : random.Next(5_000)),
            0, 0, "192.0.2.1", random.Next(100_000), random.Next(2_000), [new("cs-method", "GET"), new("cs-uri-stem", $"/item/{url}")]);
    }
}

Directory.Delete(root, recursive: true);
return 0;

static int LastPage(long count, int size) => (int)((count + size - 1) / size);

static async Task Measure(string name, Func<Task> query)
{
    var times = new List<double>();
    for (var i = 0; i < 11; i++)
    {
        var watch = Stopwatch.StartNew();
        await query();
        times.Add(watch.Elapsed.TotalMilliseconds);
    }

    var rest = times.Skip(1).Order().ToList();
    Console.WriteLine($"{name}：首次 {times[0]:F0} ms，其後 10 次中位數 {(rest[4] + rest[5]) / 2:F0} ms，最大 {rest[^1]:F0} ms");
}
