using Clio.Application;

namespace Clio.Presentation;

/// <summary>開啟中的明細面板。換列時建立新的執行個體。</summary>
public sealed class DetailViewModel : ObservableObject
{
    private object? _content;
    private string? _message;
    private bool _canRetry;

    internal DetailViewModel(RowViewModel row)
    {
        Row = row;
        if (row is IssueRowViewModel)
        {
            // 問題頁的摘要已包含全部可顯示的內容，不需另外查詢。
            _content = row;
        }
        else
        {
            _message = "正在載入明細…";
        }
    }

    public RowViewModel Row { get; }

    public string Title => Row is IssueRowViewModel ? "解析問題" : "請求明細";

    /// <summary><see cref="RequestDetailContent"/> 或 <see cref="IssueRowViewModel"/>，載入前為 <see langword="null"/>。</summary>
    public object? Content { get => _content; private set => Set(ref _content, value); }

    /// <summary>載入中、失敗或查無資料時的說明。</summary>
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public bool CanRetry { get => _canRetry; private set => Set(ref _canRetry, value); }

    internal void Show(RequestDetailContent content)
    {
        Message = null;
        Content = content;
    }

    internal ClientOrigin? Origin => (_content as RequestDetailContent)?.Origin;

    /// <param name="location">查詢中時為 <see langword="null"/>。</param>
    /// <param name="database">查詢所用的資料庫。</param>
    internal void ShowLocation(GeoLocation? location, GeoDatabaseInfo? database)
    {
        if (_content is RequestDetailContent content)
        {
            Content = content.At(location, database);
        }
    }

    internal void ShowTime(TimeZoneInfo zone)
    {
        if (_content is RequestDetailContent content)
        {
            Content = content.In(zone);
        }
    }

    internal void Fail(string message, bool canRetry)
    {
        Message = message;
        CanRetry = canRetry;
    }
}

public sealed record FieldLine(string Name, string Value)
{
    /// <summary>輔助技術讀出的項目名稱。</summary>
    public override string ToString() => $"{Name}：{Value}";
}

/// <summary>請求明細的顯示文字。</summary>
/// <param name="detail">查詢結果。</param>
/// <param name="row">清單中的同一列。</param>
/// <param name="zone">顯示時區。</param>
/// <param name="location">來源的位置，查詢中時為 <see langword="null"/>。</param>
/// <param name="database">查詢位置所用的資料庫，停用時為 <see langword="null"/>。</param>
public sealed class RequestDetailContent(
    RequestDetail detail, RequestRowViewModel row, TimeZoneInfo zone, GeoLocation? location, GeoDatabaseInfo? database)
{
    internal ClientOrigin Origin => detail.Context.Origin;

    public RequestRowViewModel Row { get; } = row;

    public IReadOnlyList<FieldLine> Facts { get; } =
    [
        new("時間", DisplayText.Time(detail.Summary.TimeUtc, zone, withOffset: true)),
        new("方法", row.Method),
        new("HTTP 狀態", row.Status),
        new("耗時", DisplayText.Grouped(detail.Summary.TimeTakenMilliseconds, " ms")),
        new("子狀態", DisplayText.Plain(detail.SubStatus)),
        new("Win32 狀態", DisplayText.Plain(detail.Win32Status)),
        new("用戶端 IP", DisplayText.Text(detail.ClientIp)),
        new("送出", DisplayText.Grouped(detail.BytesSent, " 位元組")),
        new("接收", DisplayText.Grouped(detail.BytesReceived, " 位元組")),
    ];

    /// <summary>由原始欄位推估的來源、裝置與位置。</summary>
    public IReadOnlyList<FieldLine> Source { get; } =
    [
        new("對端 IP", SourceText.Peer(detail.Context.Origin)),
        new("推估來源", detail.Context.Origin.Source ?? SourceText.UnknownSource),
        new("判讀依據", SourceText.Evidence(detail.Context.Origin)),
        new("瀏覽器", SourceText.Derived(detail.Context.Device.State, detail.Context.Device.Browser)),
        new("作業系統", SourceText.Derived(detail.Context.Device.State, detail.Context.Device.OperatingSystem)),
        new("裝置", SourceText.Derived(detail.Context.Device.State, SourceText.Device(detail.Context.Device.Kind))),
        new("來源站點", SourceText.Derived(detail.Context.Referer.State, detail.Context.Referer.Site)),
        new("位置", location is null ? "正在查詢…" : SourceText.Location(location)),
        .. database is null ? Array.Empty<FieldLine>() : [new("地理資料庫", SourceText.Database(database))],
    ];

    /// <summary>顯示位置時須一併標示的資料來源，沒有時為 <see langword="null"/>。</summary>
    public string? Attribution { get; } = location is { State: GeoState.Found } ? database?.License?.Attribution : null;

    public IReadOnlyList<FieldLine> Fields { get; } =
        [.. detail.Fields.Select(f => new FieldLine(f.Name, f.Value ?? DisplayText.Masked))];

    internal RequestDetailContent In(TimeZoneInfo zone) => new(detail, Row, zone, location, database);

    internal RequestDetailContent At(GeoLocation? place, GeoDatabaseInfo? source) => new(detail, Row, zone, place, source);
}
