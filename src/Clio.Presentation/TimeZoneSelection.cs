using System.Globalization;

namespace Clio.Presentation;

/// <summary>清單與明細共用的顯示時區。只影響文字，不影響查詢與排序，重新匯入後仍保留。</summary>
public sealed class TimeZoneSelection : ObservableObject
{
    private readonly TimeZoneInfo _local;
    private bool _isUtc;

    internal TimeZoneSelection(TimeZoneInfo local)
    {
        _local = local;
        Options = [LocalName(local), "UTC"];
    }

    /// <summary>依序為本機時區與 UTC。</summary>
    public IReadOnlyList<string> Options { get; }

    public int SelectedIndex
    {
        get => _isUtc ? 1 : 0;
        set
        {
            // 下拉選單重建項目時可能短暫傳入 -1。
            if (value >= 0 && Set(ref _isUtc, value == 1))
            {
                Changed?.Invoke();
            }
        }
    }

    internal event Action? Changed;

    internal bool IsUtc => _isUtc;

    internal TimeZoneInfo Zone => _isUtc ? TimeZoneInfo.Utc : _local;

    /// <summary>有夏令時間的時區沒有單一時差，只在明細逐筆顯示。</summary>
    private static string LocalName(TimeZoneInfo zone)
    {
        if (zone.SupportsDaylightSavingTime)
        {
            return "本機時區";
        }

        var offset = zone.BaseUtcOffset;
        var minutes = offset.Minutes == 0 ? "" : offset.ToString(@"\:mm", CultureInfo.InvariantCulture);
        return $"本機 · UTC{(offset < TimeSpan.Zero ? '-' : '+')}{Math.Abs(offset.Hours)}{minutes}";
    }
}
