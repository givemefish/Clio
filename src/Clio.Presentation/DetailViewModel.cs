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
public sealed class RequestDetailContent(RequestDetail detail, RequestRowViewModel row, TimeZoneInfo zone)
{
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

    public IReadOnlyList<FieldLine> Fields { get; } =
        [.. detail.Fields.Select(f => new FieldLine(f.Name, f.Value ?? DisplayText.Masked))];

    internal RequestDetailContent In(TimeZoneInfo zone) => new(detail, Row, zone);
}
