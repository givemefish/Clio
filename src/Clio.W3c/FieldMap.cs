using System.Collections.ObjectModel;

namespace Clio.W3c;

/// <summary>一組 <c>#Fields:</c> 的欄名與位置對應。</summary>
internal sealed class FieldMap
{
    public const string Directive = "#Fields:";

    private readonly Dictionary<string, int> _indexes;

    private FieldMap(string[] names, Dictionary<string, int> indexes)
    {
        Names = new ReadOnlyCollection<string>(names);
        _indexes = indexes;
        Date = IndexOf("date");
        Time = IndexOf("time");
        Status = IndexOf("sc-status");
        SubStatus = IndexOf("sc-substatus");
        Win32Status = IndexOf("sc-win32-status");
        BytesSent = IndexOf("sc-bytes");
        BytesReceived = IndexOf("cs-bytes");
        TimeTaken = IndexOf("time-taken");
    }

    public ReadOnlyCollection<string> Names { get; }

    public int Date { get; }
    public int Time { get; }
    public int Status { get; }
    public int SubStatus { get; }
    public int Win32Status { get; }
    public int BytesSent { get; }
    public int BytesReceived { get; }
    public int TimeTaken { get; }

    /// <summary>解析 <c>#Fields:</c> 行。沒有欄名或欄名重複時傳回 <see langword="null"/>。</summary>
    public static FieldMap? TryParse(string line)
    {
        var names = line[Directive.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var indexes = new Dictionary<string, int>(names.Length, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Length; i++)
        {
            if (!indexes.TryAdd(names[i], i))
            {
                return null;
            }
        }

        return names.Length == 0 ? null : new FieldMap(names, indexes);
    }

    public int IndexOf(string name) => _indexes.GetValueOrDefault(name, -1);
}
