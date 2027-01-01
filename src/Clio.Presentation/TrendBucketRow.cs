using Clio.Application;

namespace Clio.Presentation;

/// <summary>趨勢圖的一桶，也是桶資料表的一列。圖、表與讀值都使用同一份資料。</summary>
public sealed class TrendBucketRow : ObservableObject
{
    private readonly TrendBucket _bucket;

    internal TrendBucketRow(int index, TrendBucket bucket, TimeZoneInfo zone)
    {
        Index = index;
        _bucket = bucket;
        Time = AnalysisText.Range(bucket.Range, zone);
    }

    public int Index { get; }

    public UtcTickRange Range => _bucket.Range;

    /// <summary>顯示時區的起訖與時差。</summary>
    public string Time { get; private set; }

    /// <summary>桶內背景筆數，不受狀態條件影響。</summary>
    public string Background => AnalysisText.Count(_bucket.Background.Requests);

    public string Requests => AnalysisText.Count(_bucket.Matches.Requests);

    public string ErrorRate =>
        $"{AnalysisText.Percent(_bucket.Background.Errors)}（{AnalysisText.Count(_bucket.Background.Errors.ServerErrors)} / {AnalysisText.Count(_bucket.Background.Errors.WithStatus)}）";

    public string Latency => $"{AnalysisText.Milliseconds(_bucket.Matches.Latency)}（{AnalysisText.Count(_bucket.Matches.Latency.Samples)}）";

    public string Sent => $"{AnalysisText.Bytes(_bucket.Matches.Sent)}（{AnalysisText.Count(_bucket.Matches.Sent.Samples)}）";

    public string Received => $"{AnalysisText.Bytes(_bucket.Matches.Received)}（{AnalysisText.Count(_bucket.Matches.Received.Samples)}）";

    public string AccessibleName =>
        $"{Time}，背景 {Background} 筆，符合 {Requests} 筆，5xx 比例 {ErrorRate}，P95 {Latency}，送出 {Sent}，收到 {Received}";

    internal long BackgroundCount => _bucket.Background.Requests;

    /// <summary>繪圖用的值。沒有樣本時為 <see langword="null"/>，不可畫成 0。</summary>
    public double? Value(TrendMetric metric) => metric switch
    {
        TrendMetric.Requests => _bucket.Matches.Requests,
        TrendMetric.ErrorRate => _bucket.Background.Errors is { IsKnown: true } errors ? 100d * errors.ServerErrors / errors.WithStatus : null,
        TrendMetric.Latency => _bucket.Matches.Latency.Milliseconds,
        TrendMetric.Sent => (double?)_bucket.Matches.Sent.Bytes,
        _ => (double?)_bucket.Matches.Received.Bytes,
    };

    /// <summary>狀態條件之前的請求數，只在請求數圖作為對照。</summary>
    public double? Reference(TrendMetric metric) => metric == TrendMetric.Requests ? _bucket.Background.Requests : null;

    /// <summary>游標與鍵盤焦點共用的讀值。</summary>
    internal string Describe(TrendMetric metric) => Time + "　" + metric switch
    {
        TrendMetric.Requests => $"符合 {Requests} 筆 / 背景 {Background} 筆",
        TrendMetric.ErrorRate =>
            $"5xx 比例 {AnalysisText.Percent(_bucket.Background.Errors)}，5xx {AnalysisText.Count(_bucket.Background.Errors.ServerErrors)} 筆 / 有狀態 {AnalysisText.Count(_bucket.Background.Errors.WithStatus)} 筆，缺狀態 {AnalysisText.Count(_bucket.Background.MissingStatus)} 筆",
        TrendMetric.Latency => $"P95 {AnalysisText.Milliseconds(_bucket.Matches.Latency)}，{AnalysisText.Count(_bucket.Matches.Latency.Samples)} 筆樣本",
        TrendMetric.Sent => $"送出 {AnalysisText.Bytes(_bucket.Matches.Sent)}，{AnalysisText.Count(_bucket.Matches.Sent.Samples)} 筆樣本",
        _ => $"收到 {AnalysisText.Bytes(_bucket.Matches.Received)}，{AnalysisText.Count(_bucket.Matches.Received.Samples)} 筆樣本",
    };

    internal void ShowTime(TimeZoneInfo zone)
    {
        Time = AnalysisText.Range(Range, zone);
        Raise(nameof(Time), nameof(AccessibleName));
    }
}
