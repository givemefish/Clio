namespace Clio.Application;

/// <summary>5xx 筆數與有狀態的筆數。以原分數比較，不先換算成小數。</summary>
/// <remarks>沒有有效狀態時比例未知，排在所有已知比例（包含 0）之前。降冪排列時即為置末。</remarks>
public readonly record struct ErrorRatio : IComparable<ErrorRatio>
{
    public ErrorRatio(long serverErrors, long withStatus)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(serverErrors);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(serverErrors, withStatus);
        ServerErrors = serverErrors;
        WithStatus = withStatus;
    }

    public long ServerErrors { get; }

    public long WithStatus { get; }

    public bool IsKnown => WithStatus > 0;

    /// <summary>1/2 與 2/4 的比較結果為 0，但兩者不相等。</summary>
    public int CompareTo(ErrorRatio other) => IsKnown && other.IsKnown
        ? ((Int128)ServerErrors * other.WithStatus).CompareTo((Int128)other.ServerErrors * WithStatus)
        : IsKnown.CompareTo(other.IsKnown);
}

/// <summary>不受狀態條件影響的筆數。</summary>
public sealed record BaselineCounts
{
    public BaselineCounts(long requests, ErrorRatio errors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(requests, errors.WithStatus);
        Requests = requests;
        Errors = errors;
    }

    public long Requests { get; }

    public ErrorRatio Errors { get; }

    public long MissingStatus => Requests - Errors.WithStatus;
}

/// <summary>P95 耗時。沒有樣本時 <see cref="Milliseconds"/> 為 <see langword="null"/>，與 0 毫秒不同。</summary>
public sealed record P95Latency
{
    public static readonly P95Latency None = new(null, 0);

    public P95Latency(long? milliseconds, long samples)
    {
        Measured.Check(milliseconds is not null, samples);
        Milliseconds = milliseconds;
        Samples = samples;
    }

    public long? Milliseconds { get; }

    /// <summary>有記錄耗時的筆數。</summary>
    public long Samples { get; }

    /// <summary>升冪後要取第幾筆，從 1 起算，等於 ceil(95 × n / 100)。</summary>
    public static long Rank(long samples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 1);
        // 等值於上式，但大筆數不會溢位。
        return samples - samples / 20;
    }
}

/// <summary>單一方向的傳輸量。沒有樣本時 <see cref="Bytes"/> 為 <see langword="null"/>，與 0 位元組不同。</summary>
public sealed record ByteTotal
{
    public static readonly ByteTotal None = new(null, 0);

    public ByteTotal(Int128? bytes, long samples)
    {
        Measured.Check(bytes is not null, samples);
        Bytes = bytes;
        Samples = samples;
    }

    /// <summary>總和可能超過 <see cref="long.MaxValue"/>。</summary>
    public Int128? Bytes { get; }

    /// <summary>有記錄此方向的筆數。</summary>
    public long Samples { get; }
}

/// <summary>套用狀態條件後的指標。</summary>
/// <param name="Requests">符合筆數。</param>
/// <param name="Latency">P95 耗時。</param>
/// <param name="Sent">伺服器送出。</param>
/// <param name="Received">伺服器收到。</param>
public sealed record MatchMetrics(long Requests, P95Latency Latency, ByteTotal Sent, ByteTotal Received)
{
    public static readonly MatchMetrics None = new(0, P95Latency.None, ByteTotal.None, ByteTotal.None);
}

/// <summary>摘要。</summary>
public sealed record AnalysisSummary(BaselineCounts Baseline, MatchMetrics Matches);

/// <summary>趨勢圖的一桶。</summary>
/// <param name="Range">完整的桶範圍，不受選取的時段截斷。</param>
/// <param name="Background">桶內背景。</param>
/// <param name="Matches">桶內符合狀態條件的指標。</param>
public sealed record TrendBucket(UtcTickRange Range, BaselineCounts Background, MatchMetrics Matches);

/// <summary>趨勢圖。</summary>
/// <param name="Layout">分桶方式。背景沒有任何有效時間時為 <see langword="null"/>。</param>
/// <param name="Buckets">依時間連續排列，包含沒有請求的桶。</param>
/// <param name="MissingTime">背景中缺時而未入圖的筆數。</param>
public sealed record Trend(BucketLayout? Layout, IReadOnlyList<TrendBucket> Buckets, long MissingTime)
{
    /// <summary>建立時的唯讀快照。</summary>
    public IReadOnlyList<TrendBucket> Buckets { get; } = Array.AsReadOnly(Buckets.ToArray());
}

/// <summary>分組的一列。</summary>
public sealed record GroupRow(GroupKey Key, BaselineCounts Baseline, long Matches);

internal static class Measured
{
    public static void Check(bool hasValue, long samples)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(samples);
        if (hasValue != samples > 0)
        {
            throw new ArgumentException("有樣本時必須有值，沒有樣本時不可有值。", nameof(samples));
        }
    }
}
