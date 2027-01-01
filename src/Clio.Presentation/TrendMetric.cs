using System.Globalization;

namespace Clio.Presentation;

/// <summary>趨勢圖一次顯示一個指標。</summary>
public enum TrendMetric
{
    Requests,
    ErrorRate,
    Latency,
    Sent,
    Received,
}

/// <summary>縱軸的一條刻度。</summary>
/// <param name="Position">0 為底線，1 為頂端。</param>
/// <param name="Label">刻度文字，不含單位。</param>
public sealed record AxisTick(double Position, string Label);

/// <summary>縱軸範圍，固定由 0 開始。</summary>
public sealed class AxisScale
{
    private static readonly string[] ByteUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];

    private AxisScale(double maximum, string unit, double step, double factor)
    {
        Maximum = maximum * factor;
        Unit = unit;
        Ticks = Array.AsReadOnly(Enumerable.Range(0, (int)Math.Round(maximum / step) + 1)
            .Select(i => new AxisTick(i * step / maximum, (i * step).ToString("N0", CultureInfo.InvariantCulture))).ToArray());
    }

    /// <summary>頂端的值，單位與資料相同。</summary>
    public double Maximum { get; }

    public string Unit { get; }

    public IReadOnlyList<AxisTick> Ticks { get; }

    /// <param name="metric">指標。</param>
    /// <param name="largest">圖上的最大值。比例固定為 0 至 100%，不受此值影響。</param>
    public static AxisScale Create(TrendMetric metric, double largest)
    {
        if (metric == TrendMetric.ErrorRate)
        {
            return new(100, "%", 25, 1);
        }

        var unit = metric switch { TrendMetric.Requests => "筆", TrendMetric.Latency => "ms", _ => "B" };
        var factor = 1d;
        if (metric is TrendMetric.Sent or TrendMetric.Received)
        {
            var power = 0;
            while (power < ByteUnits.Length - 1 && largest >= 10 * factor * 1024)
            {
                factor *= 1024;
                power++;
            }

            unit = ByteUnits[power];
        }

        var value = Math.Max(largest / factor, 1);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(value / 4)));
        var step = Math.Max(1, new[] { 1, 2, 5, 10 }.Select(n => n * magnitude).First(s => s * 4 >= value * (1 - 1e-9)));
        return new(Math.Ceiling(value / step - 1e-9) * step, unit, step, factor);
    }
}
