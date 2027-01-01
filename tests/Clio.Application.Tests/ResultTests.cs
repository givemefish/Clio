namespace Clio.Application.Tests;

public class ResultTests
{
    [Fact]
    public void Ratios_compare_as_fractions_and_unknown_sorts_last()
    {
        ErrorRatio[] ratios = [new(0, 0), new(0, 5), new(1, 1), new(1, 3), new(2, 3)];

        Assert.Equal([new(1, 1), new(2, 3), new(1, 3), new(0, 5), new(0, 0)], ratios.OrderDescending());
        Assert.Equal(0, new ErrorRatio(1, 2).CompareTo(new(2, 4)));
        Assert.False(default(ErrorRatio).IsKnown);

        // 換成 double 時兩者相同，直接相乘則會溢位。
        Assert.True(new ErrorRatio(long.MaxValue - 1, long.MaxValue).CompareTo(new(long.MaxValue - 2, long.MaxValue)) > 0);
    }

    [Fact]
    public void A4_missing_samples_differ_from_real_zero()
    {
        Assert.NotEqual(P95Latency.None, new P95Latency(0, 1));
        Assert.NotEqual(ByteTotal.None, new ByteTotal(0, 1));
        Assert.Throws<ArgumentException>(() => new P95Latency(0, 0));
        Assert.Throws<ArgumentException>(() => new P95Latency(null, 1));
        Assert.Throws<ArgumentException>(() => new ByteTotal(0, 0));
        Assert.Throws<ArgumentException>(() => new ByteTotal(null, 1));
        Assert.Equal((Int128)long.MaxValue * 2, new ByteTotal((Int128)long.MaxValue * 2, 2).Bytes);
    }

    [Fact]
    public void Counts_reject_impossible_combinations()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorRatio(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorRatio(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BaselineCounts(1, new(0, 2)));
        Assert.Equal(1, new BaselineCounts(4, new(2, 3)).MissingStatus);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(19, 19)]
    [InlineData(20, 19)]
    [InlineData(21, 20)]
    [InlineData(40, 38)]
    [InlineData(41, 39)]
    [InlineData(100, 95)]
    [InlineData(long.MaxValue, 8_762_203_435_012_037_017)]
    public void P95_rank_matches_the_written_definition(long samples, long rank) => Assert.Equal(rank, P95Latency.Rank(samples));

    [Fact]
    public void P95_rank_needs_a_sample() => Assert.Throws<ArgumentOutOfRangeException>(() => P95Latency.Rank(0));
}
