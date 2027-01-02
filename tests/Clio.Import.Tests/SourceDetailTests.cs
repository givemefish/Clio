using Clio.Application;
using Clio.GeoIp;
using Clio.Presentation;

namespace Clio.Import.Tests;

/// <summary>004E：由實際檔案匯入，從明細核對來源資訊，並操作代理與地理資料庫設定。</summary>
public sealed class SourceDetailTests : ImportFixture
{
    private readonly FakePicker _picker = new();
    private readonly FakeGeoPicker _geoPicker = new();
    private readonly GatedLocator _locator = new(new MmdbLocator());

    private string ProxyPath => Path.Combine(Root, "settings", "proxy.json");

    private string GeoPath => Path.Combine(Root, "settings", "geoip.json");

    private ShellViewModel Shell(IProxySettingsStore? proxies = null) => new(
        _picker, Preparer(), Importer(), Store, TimeZoneInfo.Utc, Hooked, Rules, proxies: proxies ?? new JsonProxySettingsStore(ProxyPath),
        geo: new(_locator, new JsonGeoSettingsStore(GeoPath), _geoPicker));

    private string WriteDatabase(string name, byte[] content)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private async Task<ExplorerViewModel> ImportAsync(ShellViewModel shell)
    {
        await PrepareAsync(shell);
        shell.StartImportCommand.Execute();
        await UiThread.Until(() => shell is { Phase: ShellPhase.Results, Explorer.IsLoading: false });
        return shell.Explorer!;
    }

    private async Task PrepareAsync(ShellViewModel shell)
    {
        _picker.Next = [Write("source.log", SourceSamples.Log)];
        shell.OpenFilesCommand.Execute();
        await UiThread.Until(() => shell.Phase == ShellPhase.Prepared);
    }

    private static async Task<RequestDetailContent> OpenAsync(ExplorerViewModel explorer, string line)
    {
        explorer.SelectedRequest = explorer.Requests.Single(r => r.Line == line);
        explorer.OpenDetailCommand.Execute();
        await UiThread.Until(() => explorer.Detail!.Content is not null);
        return Content(explorer);
    }

    private static RequestDetailContent Content(ExplorerViewModel explorer) => Assert.IsType<RequestDetailContent>(explorer.Detail!.Content);

    private static string Value(RequestDetailContent detail, string name) => detail.Source.Single(l => l.Name == name).Value;

    /// <summary>對端、來源、依據、瀏覽器、作業系統、裝置、來源站點、位置。</summary>
    private static string[] Values(RequestDetailContent detail) => [.. detail.Source.Take(8).Select(l => l.Value)];

    private async Task ChooseAsync(GeoDatabaseViewModel geo, string path)
    {
        _geoPicker.Next = path;
        geo.ChooseCommand.Execute();
        await UiThread.Until(() => !geo.IsOpening && geo.ChooseCommand.CanExecute());
    }

    private static async Task OpenSettingsAsync(ShellViewModel shell)
    {
        shell.Settings.OpenCommand.Execute();
        await UiThread.Until(() => shell.Settings.Proxy!.CanEdit || shell.Settings.Proxy.IsDamaged);
    }

    private static async Task AddAsync(ProxySettingsViewModel proxy, string? network, string? field)
    {
        if (network is not null)
        {
            proxy.NetworkInput = network;
            proxy.AddNetworkCommand.Execute();
            await UiThread.Until(() => proxy.CanEdit);
        }

        if (field is not null)
        {
            proxy.FieldInput = field;
            proxy.AddFieldCommand.Execute();
            await UiThread.Until(() => proxy.CanEdit);
        }
    }

    [Fact]
    public Task E1_each_line_shows_its_own_source_device_site_and_location() => UiThread.Run(async () =>
    {
        await new JsonProxySettingsStore(ProxyPath).SaveAsync(SourceSamples.Proxies, default);
        var shell = Shell();
        await ChooseAsync(shell.Settings.Geo!, WriteDatabase("a.mmdb", SourceSamples.Database()));
        var explorer = await ImportAsync(shell);

        var proxied = await OpenAsync(explorer, "2");
        Assert.Equal(["10.0.0.2", "1.2.3.4", "對端是可信代理，由轉送欄位推估", "Chrome", "Windows", "桌上型或筆記型電腦",
            "https://ref.example:8443", "Country A（AA），Region A"], Values(proxied));
        Assert.Equal("GeoLite2-City，2026-12-01", Value(proxied, "地理資料庫"));
        Assert.Contains("MaxMind", proxied.Attribution);
        Assert.Contains(new("原始行號", "第 2 行"), proxied.Row.Location);

        var forged = await OpenAsync(explorer, "3");
        Assert.Equal(["198.51.100.9", "198.51.100.9", "對端不是可信代理，直接採用對端", "Chrome", "Windows", "桌上型或筆記型電腦",
            "未記錄", "保留網段，沒有查詢"], Values(forged));
        Assert.Null(forged.Attribution);

        Assert.Equal(["10.0.0.2", "未知", "對端是可信代理，但轉送欄位有無效的 IP", "無法辨識", "無法辨識", "無法辨識",
            "無法辨識", "來源未知，沒有查詢"], Values(await OpenAsync(explorer, "4")));
        Assert.Equal(["1.2.4.9", "1.2.4.9", "對端不是可信代理，直接採用對端", "未記錄", "未記錄", "未記錄",
            "https://ref.example", "Country B（BB）"], Values(await OpenAsync(explorer, "5")));
        Assert.Equal("私有網段，沒有查詢", Value(await OpenAsync(explorer, "7"), "位置"));

        // 對端從未被當成來源查詢。
        Assert.DoesNotContain("10.0.0.2", _locator.Located);

        foreach (var line in new[] { "2", "4" })
        {
            var detail = await OpenAsync(explorer, line);
            Assert.All(detail.Source.Concat(detail.Facts).Concat(detail.Fields), l => Assert.DoesNotContain(SampleLogs.Secret, l.ToString()));
            foreach (var name in new[] { "cs(User-Agent)", "cs(Referer)", "X-Forwarded-For" })
            {
                Assert.Equal("••••", detail.Fields.Single(f => f.Name == name).Value);
            }
        }
    });

    [Fact]
    public Task E1_without_settings_the_peer_is_the_source_and_locations_are_off() => UiThread.Run(async () =>
    {
        var shell = Shell();
        await shell.RestoreSettingsAsync();
        var detail = await OpenAsync(await ImportAsync(shell), "2");
        Assert.Equal(("10.0.0.2", "未啟用地理資料庫"), (Value(detail, "推估來源"), Value(detail, "位置")));
        Assert.DoesNotContain(detail.Source, l => l.Name == "地理資料庫");
        Assert.Null(shell.Notice);
        Assert.Empty(shell.Settings.Geo!.Facts);
        Assert.False(shell.Settings.Geo.DisableCommand.CanExecute());
    });

    [Fact]
    public Task E1_every_state_has_its_own_text() => UiThread.Run(async () =>
    {
        var row = (await ImportAsync(Shell())).Requests[0];
        string[] origins = [.. Enum.GetValues<OriginUnknownReason>().Select(r => SourceTextOf(
            ClientOrigin.Unknown(r is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid ? null : System.Net.IPAddress.Loopback, r)))];
        Assert.Equal(origins.Length, origins.Distinct().Count());
        Assert.DoesNotContain("無法判讀", origins);

        string[] states = [.. Enum.GetValues<GeoState>().Where(s => s != GeoState.Found).Select(s => Content(new(ClientOrigin.Direct(
            System.Net.IPAddress.Loopback)), GeoLocation.Without(s)).Source.Single(l => l.Name == "位置").Value)];
        Assert.Equal(states.Length, states.Distinct().Count());
        Assert.DoesNotContain("", states);
        Assert.Equal("正在查詢…", Content(RequestContext.None, null).Source.Single(l => l.Name == "位置").Value);
        Assert.Equal("未判讀", Content(RequestContext.None, null).Source.Single(l => l.Name == "瀏覽器").Value);

        string SourceTextOf(ClientOrigin origin) => Content(new(origin), null).Source.Single(l => l.Name == "判讀依據").Value;

        RequestDetailContent Content(RequestContext context, GeoLocation? location)
        {
            var summary = new RequestSummary(new(default, 1, 1), null, null, null, null, null);
            return new(new(summary, null, null, null, null, null, []) { Context = context },
                row, TimeZoneInfo.Utc, location, null);
        }
    });

    [Fact]
    public Task E2_proxies_are_validated_saved_and_removed() => UiThread.Run(async () =>
    {
        var shell = Shell();
        await OpenSettingsAsync(shell);
        var proxy = shell.Settings.Proxy!;
        Assert.False(shell.CanOpen);
        Assert.False(File.Exists(ProxyPath));
        Assert.Contains("沒有可信網段", proxy.Hint);

        foreach (var invalid in new[] { "", "10.0.0.1/8", "10.0.0.1", "10.0.0.0/33", "proxy.example" })
        {
            await AddAsync(proxy, invalid, null);
            Assert.StartsWith("請輸入網段的起點與長度", proxy.NetworkError);
            Assert.Equal(invalid, proxy.NetworkInput);
        }

        Assert.False(File.Exists(ProxyPath));
        await AddAsync(proxy, " 10.0.0.0/8 ", null);
        Assert.Equal(("", null), (proxy.NetworkInput, proxy.NetworkError));
        Assert.Contains("沒有轉送欄位", proxy.Hint);
        await AddAsync(proxy, "::ffff:10.0.0.0/104", "has space");
        Assert.Equal(("清單已經有這個網段。", true), (proxy.NetworkError, proxy.FieldError?.StartsWith("請輸入 #Fields")));
        await AddAsync(proxy, "2001:db8::/32", "X-Forwarded-For");
        await AddAsync(proxy, null, "x-forwarded-for");
        Assert.Equal("清單已經有這個欄位。", proxy.FieldError);
        Assert.Equal(["10.0.0.0/8", "2001:db8::/32"], proxy.Networks.Select(n => n.Text));
        Assert.Equal(["X-Forwarded-For"], proxy.Fields.Select(n => n.Text));
        Assert.Contains("由右往左", proxy.Hint);
        Assert.Equal(proxy.Saved, await new JsonProxySettingsStore(ProxyPath).LoadAsync(default));

        proxy.Networks[1].RemoveCommand.Execute();
        await UiThread.Until(() => proxy.CanEdit);
        Assert.Equal(SourceSamples.Proxies, await new JsonProxySettingsStore(ProxyPath).LoadAsync(default));
        proxy.Fields[0].RemoveCommand.Execute();
        await UiThread.Until(() => proxy.CanEdit);
        Assert.Empty((await new JsonProxySettingsStore(ProxyPath).LoadAsync(default)).ForwardedFields);

        // 還沒有結果，不需要提示重新匯入。
        shell.Settings.CloseCommand.Execute();
        Assert.Null(shell.Notice);
        Assert.True(shell.CanOpen);
    });

    [Fact]
    public Task E2_changed_proxies_ask_for_a_new_import() => UiThread.Run(async () =>
    {
        var shell = Shell();
        var explorer = await ImportAsync(shell);
        Assert.Equal("10.0.0.2", Value(await OpenAsync(explorer, "2"), "推估來源"));

        await OpenSettingsAsync(shell);
        await AddAsync(shell.Settings.Proxy!, "10.0.0.0/8", "X-Forwarded-For");
        Assert.True(shell.Settings.IsOutdated && explorer.IsProxyOutdated);
        shell.Settings.CloseCommand.Execute();
        Assert.Equal("可信代理設定已變更", shell.Notice!.Title);
        Assert.Equal("10.0.0.2", Value(Content(explorer), "推估來源"));

        // 取消與失敗都保留原結果與提示。
        Hooked.BeforeWrite = _ =>
        {
            shell.CancelImportCommand.Execute();
            return Task.CompletedTask;
        };
        Assert.Same(explorer, await ImportAsync(shell));
        Assert.Equal("匯入已取消", shell.Notice!.Title);
        Hooked.BeforeWrite = _ => throw new StorageException(ImportFailureReason.DiskFull, "x");
        Assert.Same(explorer, await ImportAsync(shell));
        Assert.True(explorer.IsProxyOutdated);
        Assert.Equal("10.0.0.2", Value(await OpenAsync(explorer, "2"), "推估來源"));
        Hooked.BeforeWrite = null;

        explorer = await ImportAsync(shell);
        Assert.False(shell.Settings.IsOutdated || explorer.IsProxyOutdated);
        Assert.Equal("1.2.3.4", Value(await OpenAsync(explorer, "2"), "推估來源"));

        // 改回相同的設定就不再提示。
        await OpenSettingsAsync(shell);
        shell.Settings.Proxy!.Fields[0].RemoveCommand.Execute();
        await UiThread.Until(() => shell.Settings.IsOutdated);
        await AddAsync(shell.Settings.Proxy, null, "X-Forwarded-For");
        Assert.False(shell.Settings.IsOutdated);
        shell.Settings.CloseCommand.Execute();
        Assert.Null(shell.Notice);
    });

    [Fact]
    public Task E2_damaged_or_unsaved_proxies_are_explained() => UiThread.Run(async () =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProxyPath)!);
        await File.WriteAllTextAsync(ProxyPath, "broken");
        var shell = Shell();
        await OpenSettingsAsync(shell);
        var proxy = shell.Settings.Proxy!;
        Assert.Equal((true, false), (proxy.IsDamaged, proxy.CanEdit));
        Assert.Contains("無法讀取可信代理設定", proxy.Problem);
        Assert.Equal("broken", await File.ReadAllTextAsync(ProxyPath));
        proxy.ResetCommand.Execute();
        await UiThread.Until(() => proxy.CanEdit);
        Assert.Equal((false, null), (proxy.IsDamaged, proxy.Problem));
        Assert.Equal(ProxySettings.Empty, await new JsonProxySettingsStore(ProxyPath).LoadAsync(default));

        shell = Shell(new ReadOnlyProxies());
        await OpenSettingsAsync(shell);
        proxy = shell.Settings.Proxy!;
        await AddAsync(proxy, "192.0.2.0/24", null);
        Assert.Equal(("192.0.2.0/24", "無法儲存可信代理設定，設定維持原狀。"), (proxy.NetworkInput, proxy.Problem));
        proxy.Networks[0].RemoveCommand.Execute();
        await UiThread.Until(() => proxy.CanEdit);
        Assert.Equal(["10.0.0.0/8"], proxy.Networks.Select(n => n.Text));
    });

    [Fact]
    public Task E2_a_database_is_chosen_replaced_disabled_and_remembered() => UiThread.Run(async () =>
    {
        var shell = Shell();
        var geo = shell.Settings.Geo!;
        var explorer = await ImportAsync(shell);
        Assert.Equal("未啟用地理資料庫", Value(await OpenAsync(explorer, "5"), "位置"));

        // 開啟中的明細直接更新，不需重新匯入。
        await ChooseAsync(geo, WriteDatabase("a.mmdb", SourceSamples.Database()));
        Assert.Equal("Country B（BB）", Value(Content(explorer), "位置"));
        Assert.Equal(["GeoLite2-City", "2026-12-01", "合成資料", "MaxMind"], geo.Facts.Take(4).Select(f => f.Value));
        Assert.Contains(geo.Facts, f => f.Name == "授權" && f.Value.Contains("30 天"));
        Assert.Contains("a.mmdb", await File.ReadAllTextAsync(GeoPath));

        // 取消選檔與無效的檔案都沿用原本的資料庫。
        _geoPicker.Next = null;
        geo.ChooseCommand.Execute();
        Assert.Null(geo.Problem);
        foreach (var (name, content, problem) in new[]
        {
            ("text.mmdb", "not a database"u8.ToArray(), "不是 MaxMind DB 格式"),
            ("asn.mmdb", SourceSamples.Database("GeoLite2-ASN"), "不是國家或城市資料庫"),
        })
        {
            await ChooseAsync(geo, WriteDatabase(name, content));
            Assert.Contains(problem, geo.Problem);
            Assert.EndsWith("仍使用原本的資料庫。", geo.Problem);
            Assert.Equal("Country B（BB）", Value(Content(explorer), "位置"));
            Assert.Contains("a.mmdb", await File.ReadAllTextAsync(GeoPath));
        }

        _geoPicker.Next = WriteDatabase("b.mmdb", SourceSamples.Database("Custom-Country"));
        _locator.BeforeOpen = token => Task.Delay(Timeout.Infinite, token);
        geo.ChooseCommand.Execute();
        Assert.True(geo is { IsOpening: true, StateText: "正在載入資料庫…" });
        geo.CancelCommand.Execute();
        await UiThread.Until(() => !geo.IsOpening);
        Assert.Equal("已取消載入。仍使用原本的資料庫。", geo.Problem);
        _locator.BeforeOpen = null;

        await ChooseAsync(geo, _geoPicker.Next!);
        Assert.Null(geo.Problem);
        Assert.Equal("Custom-Country，2026-12-01", Value(Content(explorer), "地理資料庫"));
        Assert.Contains(geo.Facts, f => f.Name == "授權" && f.Value.Contains("自行向提供者確認"));
        Assert.Null(Content(explorer).Attribution);

        geo.DisableCommand.Execute();
        await UiThread.Until(() => geo.Database is null && geo.ChooseCommand.CanExecute());
        Assert.Equal("未啟用地理資料庫", Value(Content(explorer), "位置"));
        Assert.False(File.Exists(GeoPath));
        Assert.Equal("未啟用，不查詢位置。", geo.StateText);
    });

    [Fact]
    public Task E2_the_remembered_database_is_restored_or_explained() => UiThread.Run(async () =>
    {
        var path = WriteDatabase("a.mmdb", SourceSamples.Database());
        await new JsonGeoSettingsStore(GeoPath).SaveAsync(path, default);
        var shell = Shell();
        await shell.RestoreSettingsAsync();
        Assert.Equal(("GeoLite2-City", null), (shell.Settings.Geo!.Database!.Type, shell.Notice));
        await _locator.CloseAsync();

        // 檔案消失時提示一次，匯入照常，也可以停用來忘記它。
        File.Delete(path);
        shell = Shell();
        await shell.RestoreSettingsAsync();
        Assert.Equal("地理資料庫未啟用", shell.Notice!.Title);
        Assert.Contains("找不到檔案", shell.Notice.Message);
        Assert.Equal("未啟用地理資料庫", Value(await OpenAsync(await ImportAsync(shell), "5"), "位置"));
        shell.Settings.Geo!.DisableCommand.Execute();
        await UiThread.Until(() => shell.Settings.Geo is { Problem: null });
        Assert.False(File.Exists(GeoPath));

        await File.WriteAllTextAsync(GeoPath, "{}");
        shell = Shell();
        await shell.RestoreSettingsAsync();
        Assert.Contains("無法讀取上次選擇的資料庫位置", shell.Notice!.Message);
    });

    [Fact]
    public Task E4_late_locations_never_replace_the_current_row_or_database() => UiThread.Run(async () =>
    {
        await new JsonProxySettingsStore(ProxyPath).SaveAsync(SourceSamples.Proxies, default);
        var shell = Shell();
        var geo = shell.Settings.Geo!;
        await ChooseAsync(geo, WriteDatabase("a.mmdb", SourceSamples.Database()));
        var explorer = await ImportAsync(shell);
        var first = new TaskCompletionSource();
        _locator.BeforeReply = source => source == "1.2.3.4" ? first.Task : Task.CompletedTask;

        // 其他欄位先顯示，位置稍後補上。
        var waiting = await OpenAsync(explorer, "2");
        Assert.Equal(("1.2.3.4", "正在查詢…", null), (Value(waiting, "推估來源"), Value(waiting, "位置"), waiting.Attribution));
        await OpenAsync(explorer, "5");
        await UiThread.Until(() => Value(Content(explorer), "位置") == "Country B（BB）");
        first.SetResult();
        await UiThread.Until(() => _locator.Pending == 0);
        await Task.Delay(20);
        Assert.Equal(("5", "Country B（BB）"), (Content(explorer).Row.Line, Value(Content(explorer), "位置")));

        // 更換資料庫時，舊資料庫的晚到結果不覆蓋新結果。
        var old = new TaskCompletionSource();
        _locator.BeforeReply = _ => old.Task;
        await OpenAsync(explorer, "2");
        _locator.BeforeReply = null;
        await ChooseAsync(geo, WriteDatabase("b.mmdb", SourceSamples.Database("DBIP-City-Lite", "Region New")));
        Assert.Equal("Country A（AA），Region New", Value(Content(explorer), "位置"));
        old.SetResult();
        await UiThread.Until(() => _locator.Pending == 0);
        await Task.Delay(20);
        Assert.Equal("Country A（AA），Region New", Value(Content(explorer), "位置"));
        Assert.Contains("DB-IP", Content(explorer).Attribution);

        // 關閉明細後不再出現。查詢失敗只影響位置。
        var closed = new TaskCompletionSource();
        _locator.BeforeReply = _ => closed.Task;
        explorer.CloseDetailCommand.Execute();
        await OpenAsync(explorer, "5");
        explorer.CloseDetailCommand.Execute();
        closed.SetResult();
        await UiThread.Until(() => _locator.Pending == 0);
        await Task.Delay(20);
        Assert.Null(explorer.Detail);
        _locator.BeforeReply = _ => Task.FromException(new IOException(SampleLogs.Secret));
        var failed = await OpenAsync(explorer, "2");
        await UiThread.Until(() => Value(Content(explorer), "位置") != "正在查詢…");
        Assert.Equal(("1.2.3.4", "無法查詢，資料庫可能已損壞"), (Value(failed, "推估來源"), Value(Content(explorer), "位置")));
    });

    [Fact]
    public Task Closing_the_program_does_not_wait_for_a_stuck_database() => UiThread.Run(async () =>
    {
        var shell = Shell();
        var stuck = new TaskCompletionSource();
        _locator.BeforeOpen = _ => stuck.Task;
        _geoPicker.Next = WriteDatabase("a.mmdb", SourceSamples.Database());
        shell.Settings.Geo!.ChooseCommand.Execute();
        Assert.Empty(await shell.ShutDownAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(shell.Settings.Geo.ChooseCommand.CanExecute());
        stuck.SetResult();
        await UiThread.Until(() => !shell.Settings.Geo.IsOpening);
        Assert.Null(shell.Settings.Geo.Database);
        Assert.False(File.Exists(GeoPath));
    });

    private sealed class ReadOnlyProxies : IProxySettingsStore
    {
        public Task<ProxySettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(SourceSamples.Proxies);

        public Task SaveAsync(ProxySettings settings, CancellationToken cancellationToken) => throw new IOException(SampleLogs.Secret);
    }
}
