namespace Clio.Application;

/// <summary>固定 UTC 長度的時間分桶，對齊公元 1 年 UTC 零時起的整數倍。只描述範圍，不配置各桶。</summary>
public sealed record BucketLayout
{
    /// <summary>含首尾桶的上限。</summary>
    public const int MaxCount = 360;

    private static readonly long[] Widths =
    [
        TimeSpan.TicksPerMinute,
        5 * TimeSpan.TicksPerMinute,
        15 * TimeSpan.TicksPerMinute,
        TimeSpan.TicksPerHour,
        6 * TimeSpan.TicksPerHour,
        TimeSpan.TicksPerDay,
    ];

    private BucketLayout(long width, long firstIndex, int count) => (Width, FirstIndex, Count) = (width, firstIndex, count);

    /// <summary>每桶的 ticks。</summary>
    public long Width { get; }

    /// <summary>第一桶的起點除以 <see cref="Width"/>。</summary>
    public long FirstIndex { get; }

    public int Count { get; }

    /// <summary>從 0 開始的桶。最後一桶不超過 <see cref="UtcTickRange.MaxEnd"/>。</summary>
    public UtcTickRange this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            var start = (FirstIndex + index) * Width;
            return new(start, Math.Min(start + Width, UtcTickRange.MaxEnd));
        }
    }

    /// <summary>選擇能容納首尾時間的最小粒度。</summary>
    /// <param name="earliest">背景最早的有效時間。沒有有效時間時，兩者皆為 <see langword="null"/>。</param>
    /// <param name="latest">背景最晚的有效時間，包含在最後一桶。</param>
    /// <returns>沒有有效時間時為 <see langword="null"/>。</returns>
    public static BucketLayout? Create(long? earliest, long? latest)
    {
        if (earliest is null && latest is null)
        {
            return null;
        }

        if (earliest is not { } first || latest is not { } last)
        {
            throw new ArgumentException("最早與最晚時間必須同時提供。");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(first, nameof(earliest));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(last, UtcTickRange.MaxEnd, nameof(latest));
        ArgumentOutOfRangeException.ThrowIfLessThan(last, first, nameof(latest));

        for (var step = 0; ; step++)
        {
            // 超過一天後逐次倍增。
            var width = step < Widths.Length ? Widths[step] : Widths[^1] << (step - Widths.Length + 1);
            var count = last / width - first / width + 1;
            if (count <= MaxCount)
            {
                return new(width, first / width, (int)count);
            }
        }
    }

    /// <summary>時間所屬的桶。不在圖上時為 <see langword="null"/>。</summary>
    public int? IndexOf(long ticks)
    {
        if (ticks is < 0 or >= UtcTickRange.MaxEnd)
        {
            return null;
        }

        var index = ticks / Width - FirstIndex;
        return index >= 0 && index < Count ? (int)index : null;
    }

    /// <summary>首尾兩桶的完整範圍。先後順序不影響結果，兩者相同時為單一桶。</summary>
    public UtcTickRange Select(int anchor, int focus) =>
        new(this[Math.Min(anchor, focus)].Start, this[Math.Max(anchor, focus)].End);
}
