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

public abstract class RowViewModel(EntryKey key, string source)
{
    public EntryKey Key { get; } = key;

    public string Source { get; } = source;

    public string Line { get; } = DisplayText.Plain(key.LineNumber);

    /// <summary>螢幕助讀程式讀出的整列內容。</summary>
    public abstract string AccessibleName { get; }

    // WPF 以 ToString 作為清單項目的備用名稱。
    public override string ToString() => AccessibleName;
}

public sealed class RequestRowViewModel(RequestSummary summary, string source, TimeZoneInfo zone) : RowViewModel(summary.Key, source)
{
    public string Time { get; } = DisplayText.Time(summary.TimeUtc, zone);

    public string Method { get; } = DisplayText.Text(summary.Method);

    public string Path { get; } = DisplayText.Text(summary.UriStem);

    public string Status { get; } = DisplayText.Plain(summary.Status);

    public StatusTone Tone { get; } = ToneOf(summary.Status);

    public string Duration { get; } = DisplayText.Grouped(summary.TimeTakenMilliseconds);

    public override string AccessibleName =>
        $"HTTP {Status}，路徑 {Path}，方法 {Method}，時間 {Time}，耗時毫秒 {Duration}，{Source} 第 {Line} 行";

    private static StatusTone ToneOf(int? status) => status switch
    {
        >= 500 => StatusTone.ServerError,
        >= 400 => StatusTone.ClientError,
        >= 300 => StatusTone.Redirect,
        >= 200 => StatusTone.Success,
        _ => StatusTone.Unknown,
    };
}

public sealed class IssueRowViewModel(IssueSummary summary, string source) : RowViewModel(summary.Key, source)
{
    public string Problem { get; } = DisplayText.Issue(summary.Kind).Title;

    public string Explanation { get; } = DisplayText.Issue(summary.Kind).Explanation;

    public string Field { get; } = summary.FieldName ?? "未指定";

    public override string AccessibleName => $"{Problem}，相關欄位 {Field}，{Source} 第 {Line} 行";
}
