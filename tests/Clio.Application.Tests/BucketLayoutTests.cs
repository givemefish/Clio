namespace Clio.Application.Tests;

public class BucketLayoutTests
{
    private const long Minute = TimeSpan.TicksPerMinute;
    private const long Day = TimeSpan.TicksPerDay;

    private static BucketLayout Create(long earliest, long latest)
    {
        var layout = Assert.IsType<BucketLayout>(BucketLayout.Create(earliest, latest));
        Assert.InRange(layout.Count, 1, BucketLayout.MaxCount);
        Assert.Equal(0, layout.IndexOf(earliest));
        Assert.Equal(layout.Count - 1, layout.IndexOf(latest));
        return layout;
    }

    [Fact]
    public void A2_sample_boundaries_fall_in_the_documented_minutes()
    {
        var layout = Create(SampleT.At("10:00:00"), SampleT.At("10:03:00"));

        Assert.Equal((Minute, 4), (layout.Width, layout.Count));
        Assert.Equal(SampleT.Minutes.Select(m => SampleT.At(m.Start)), Enumerable.Range(0, 4).Select(i => layout[i].Start));
        var start = SampleT.At("10:01:00");
        var end = SampleT.At("10:02:00");
        Assert.Equal(new UtcTickRange(start, end), layout[1]);
        Assert.Equal([0, 1, 1, 2], new[] { start - 1, start, end - 1, end }.Select(layout.IndexOf));
        Assert.Equal(end - 1, SampleT.At("10:01:59.9999999"));
        Assert.Equal([false, true, true, false], new[] { start - 1, start, end - 1, end }.Select(layout[1].Contains));
        Assert.Null(layout.IndexOf(layout[0].Start - 1));
        Assert.Null(layout.IndexOf(layout[3].End));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => layout[4]);
    }

    [Fact]
    public void A2_no_valid_time_has_no_layout()
    {
        Assert.Null(BucketLayout.Create(null, null));
        Assert.Throws<ArgumentException>(() => BucketLayout.Create(1, null));
        Assert.Throws<ArgumentException>(() => BucketLayout.Create(null, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BucketLayout.Create(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BucketLayout.Create(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BucketLayout.Create(0, UtcTickRange.MaxEnd));
    }

    [Fact]
    public void A2_first_and_last_legal_times_have_valid_buckets()
    {
        Assert.Equal(UtcTickRange.MaxEnd, DateTime.MaxValue.Ticks + 1);
        Assert.Equal(new(0, Minute), Create(DateTime.MinValue.Ticks, DateTime.MinValue.Ticks)[0]);

        var last = Create(DateTime.MaxValue.Ticks, DateTime.MaxValue.Ticks);
        Assert.Equal(new(UtcTickRange.MaxEnd - Minute, UtcTickRange.MaxEnd), last[0]);
        Assert.Null(last.IndexOf(UtcTickRange.MaxEnd));
        Assert.Null(last.IndexOf(-1));
    }

    [Fact]
    public void A2_the_whole_calendar_stays_within_the_limit()
    {
        var layout = Create(DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);

        // 3,652,059 天，每桶 16,384 天。8,192 天需要 446 桶。
        Assert.Equal((16_384 * Day, 223), (layout.Width, layout.Count));
        Assert.Equal(UtcTickRange.MaxEnd, layout[222].End);
        Assert.Equal(new(0, UtcTickRange.MaxEnd), layout.Select(222, 0));
    }

    [Fact]
    public void A2_360_minutes_fit_and_361_move_to_the_next_width()
    {
        var start = SampleT.At("00:00:00");

        var full = Create(start, start + 360 * Minute - 1);
        Assert.Equal((Minute, 360), (full.Width, full.Count));
        var wider = Create(start, start + 360 * Minute);
        Assert.Equal((5 * Minute, 73), (wider.Width, wider.Count));

        // 跨度不足 360 分鐘，但首尾各占一桶時仍為 361 桶。
        var unaligned = Create(start + Minute - 1, start + 360 * Minute);
        Assert.Equal(5 * Minute, unaligned.Width);
    }

    /// <param name="minutes">自當日零時起，恰好填滿 360 桶的分鐘數。</param>
    /// <param name="width">填滿時每桶的分鐘數。</param>
    /// <param name="next">多一個 tick 後每桶的分鐘數。</param>
    [Theory]
    [InlineData(1_800, 5, 15)]
    [InlineData(5_400, 15, 60)]
    [InlineData(21_600, 60, 360)]
    [InlineData(129_600, 360, 1_440)]
    [InlineData(518_400, 1_440, 2_880)]
    public void A2_widths_follow_the_documented_order(long minutes, long width, long next)
    {
        // 第 739,000 天可被 2 整除，各粒度都由此對齊。
        const long start = 739_000 * Day;

        var full = Create(start, start + minutes * Minute - 1);
        Assert.Equal((width * Minute, 360), (full.Width, full.Count));
        Assert.Equal(next * Minute, Create(start, start + minutes * Minute).Width);
    }

    [Fact]
    public void A2_buckets_align_to_the_calendar_origin_and_are_contiguous()
    {
        var layout = Create(SampleT.At("03:07:00"), SampleT.At("23:59:59"));

        Assert.Equal(5 * Minute, layout.Width);
        Assert.Equal(SampleT.At("03:05:00"), layout[0].Start);
        Assert.All(Enumerable.Range(1, layout.Count - 1), i => Assert.Equal(layout[i - 1].End, layout[i].Start));
    }

    [Fact]
    public void A2_selection_is_the_same_in_both_directions()
    {
        var layout = Create(SampleT.At("10:00:00"), SampleT.At("10:03:00"));
        var expected = new UtcTickRange(SampleT.At("10:01:00"), SampleT.At("10:03:00"));

        Assert.Equal(expected, layout.Select(1, 2));
        Assert.Equal(expected, layout.Select(2, 1));
        Assert.Equal(layout[1], layout.Select(1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => layout.Select(0, 4));
    }
}
