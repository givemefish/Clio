using System.Globalization;
using Clio.Application;

namespace Clio.Presentation;

/// <summary>分析頁的時間、比例與單位文字。時間以 ticks 處理，不經過浮點秒。</summary>
internal static class AnalysisText
{
    /// <summary>沒有樣本，與 0 不同。</summary>
    public const string NoData = "—";

    private const string DateFormat = "yyyy-MM-dd HH:mm:ss.FFFFFFF";

    /// <summary>最大合法時間的下一個 tick。沒有對應的 <see cref="DateTime"/>，以 24 時表示。</summary>
    private const string MaxEndText = "9999-12-31 24:00:00";

    private static readonly string[] InputFormats =
    [
        "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm",
    ];

    public static string Utc(long ticks) =>
        ticks == UtcTickRange.MaxEnd ? MaxEndText : new DateTime(ticks).ToString(DateFormat, CultureInfo.InvariantCulture);

    public static string UtcRange(UtcTickRange range) => $"{Utc(range.Start)} ≤ UTC < {Utc(range.End)}";

    /// <summary>顯示時區的起訖。時差相同只寫一次，不同時（例如夏令時間切換）分別標示。</summary>
    public static string Range(UtcTickRange range, TimeZoneInfo zone)
    {
        var start = Local(range.Start, zone);
        if (range.End == UtcTickRange.MaxEnd)
        {
            return $"{Date(start)} {Offset(start)} 至 {MaxEndText} UTC+00:00";
        }

        var end = Local(range.End, zone);
        var endText = end.Date == start.Date ? end.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) : Date(end);
        return start.Offset == end.Offset
            ? $"{Date(start)} 至 {endText} {Offset(end)}"
            : $"{Date(start)} {Offset(start)} 至 {endText} {Offset(end)}";
    }

    public static DateTimeOffset Local(long ticks, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(new DateTimeOffset(ticks, TimeSpan.Zero), zone);

    /// <summary>解析明示為 UTC 的輸入，最多七位小數，可帶結尾的 Z。不接受其他時差。</summary>
    public static long? ParseUtc(string text)
    {
        text = text.Trim();
        if (text.EndsWith('Z') || text.EndsWith('z'))
        {
            text = text[..^1];
        }

        return text.Replace('T', ' ') == MaxEndText
            ? UtcTickRange.MaxEnd
            : DateTime.TryParseExact(text, InputFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
                ? value.Ticks
                : null;
    }

    public static string Percent(ErrorRatio ratio) => ratio.IsKnown
        ? Math.Round(100m * ratio.ServerErrors / ratio.WithStatus, 2, MidpointRounding.AwayFromZero)
            .ToString("0.00", CultureInfo.InvariantCulture) + "%"
        : NoData;

    public static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Milliseconds(P95Latency value) => value.Milliseconds is { } ms ? Count(ms) + " ms" : NoData;

    public static string Bytes(ByteTotal value) =>
        value.Bytes is { } bytes ? bytes.ToString("N0", CultureInfo.InvariantCulture) + " B" : NoData;

    public static string Width(long ticks) => ticks switch
    {
        < TimeSpan.TicksPerHour => $"每桶 {ticks / TimeSpan.TicksPerMinute} 分鐘",
        < TimeSpan.TicksPerDay => $"每桶 {ticks / TimeSpan.TicksPerHour} 小時",
        _ => $"每桶 {Count(ticks / TimeSpan.TicksPerDay)} 天",
    };

    private static string Date(DateTimeOffset time) => time.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static string Offset(DateTimeOffset time) => time.ToString("'UTC'zzz", CultureInfo.InvariantCulture);
}
