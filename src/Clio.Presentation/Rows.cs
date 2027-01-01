using Clio.Application;

namespace Clio.Presentation;

public enum StatusTone
{
    Unknown,
    Success,
    Redirect,
    ClientError,
    ServerError,
}

public abstract class RowViewModel(EntryKey key, SourceInfo source) : ObservableObject
{
    public EntryKey Key { get; } = key;

    /// <summary>來源檔名，重名時附序號。</summary>
    public string Source { get; } = source.File;

    public string Host { get; } = source.Host;

    /// <summary>明細的來源位置，請求與問題共用。</summary>
    public IReadOnlyList<FieldLine> Location { get; } =
    [
        new("環境", source.Environment),
        new("主機", source.Host),
        new("辨識依據", source.Evidence),
        new("站台", source.Site),
        new("來源檔案", source.File),
        new("原始行號", $"第 {key.LineNumber} 行"),
    ];

    public string Line { get; } = DisplayText.Plain(key.LineNumber);

    /// <summary>螢幕助讀程式讀出的整列內容。</summary>
    public abstract string AccessibleName { get; }

    // WPF 以 ToString 作為清單項目的備用名稱。
    public override string ToString() => AccessibleName;
}

public sealed class RequestRowViewModel(RequestSummary summary, SourceInfo source, TimeZoneInfo zone) : RowViewModel(summary.Key, source)
{
    private string _time = DisplayText.Time(summary.TimeUtc, zone);

    /// <summary>一律含日期，跨日與切換時區時不會誤認。</summary>
    public string Time { get => _time; private set => Set(ref _time, value); }

    public string Method { get; } = DisplayText.Text(summary.Method);

    public string Path { get; } = DisplayText.Text(summary.UriStem);

    public string Status { get; } = DisplayText.Plain(summary.Status);

    public StatusTone Tone { get; } = ToneOf(summary.Status);

    public string Duration { get; } = DisplayText.Grouped(summary.TimeTakenMilliseconds);

    public override string AccessibleName =>
        $"HTTP {Status}，路徑 {Path}，方法 {Method}，時間 {Time}，耗時毫秒 {Duration}，{Host}，{Source} 第 {Line} 行";

    internal void ShowTime(TimeZoneInfo zone)
    {
        Time = DisplayText.Time(summary.TimeUtc, zone);
        Raise(nameof(AccessibleName));
    }

    private static StatusTone ToneOf(int? status) => status switch
    {
        >= 500 => StatusTone.ServerError,
        >= 400 => StatusTone.ClientError,
        >= 300 => StatusTone.Redirect,
        >= 200 => StatusTone.Success,
        _ => StatusTone.Unknown,
    };
}

public sealed class IssueRowViewModel(IssueSummary summary, SourceInfo source) : RowViewModel(summary.Key, source)
{
    public string Problem { get; } = DisplayText.Issue(summary.Kind).Title;

    public string Explanation { get; } = DisplayText.Issue(summary.Kind).Explanation;

    public string Field { get; } = summary.FieldName ?? "未指定";

    public override string AccessibleName => $"{Problem}，相關欄位 {Field}，{Host}，{Source} 第 {Line} 行";
}
