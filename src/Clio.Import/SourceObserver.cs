using System.Net;
using Clio.Application;
using Clio.W3c;

namespace Clio.Import;

/// <summary>收集一個檔案中可辨識主機與站台的欄位。只保留第一個值與是否出現其他值。</summary>
internal sealed class SourceObserver(SourceRules rules)
{
    private readonly Dictionary<string, string> _hostsByIp = rules.ServerIps
        .GroupBy(r => r.Address, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Last().Host, StringComparer.OrdinalIgnoreCase);

    private string? _lastIp;

    /// <summary><c>s-computername</c>。</summary>
    public NameTally Computer { get; } = new();

    /// <summary><c>s-sitename</c>。</summary>
    public NameTally Site { get; } = new();

    /// <summary><c>s-ip</c>，不含本機迴路位址，因為每台主機都可能記錄到。</summary>
    public NameTally ServerIp { get; } = new();

    /// <summary><c>s-ip</c> 經本機對照表得到的主機。</summary>
    public NameTally MappedHost { get; } = new();

    public void Add(W3cLogEntry entry)
    {
        Computer.Add(entry.GetValue("s-computername"));
        Site.Add(entry.GetValue("s-sitename"));

        var ip = entry.GetValue("s-ip");
        if (ip is null || ip == _lastIp)
        {
            return;
        }

        _lastIp = ip;
        if (!IPAddress.TryParse(ip, out var address) || !IPAddress.IsLoopback(address))
        {
            ServerIp.Add(ip);
            MappedHost.Add(_hostsByIp.GetValueOrDefault(ip));
        }
    }
}

/// <summary>比對名稱是否前後一致，不分大小寫，保留先出現的寫法。</summary>
internal sealed class NameTally
{
    public string? First { get; private set; }

    public bool HasConflict { get; private set; }

    /// <summary>唯一的名稱。沒有值或互相衝突時為 <see langword="null"/>。</summary>
    public string? Single => HasConflict ? null : First;

    public void Add(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (First is null)
        {
            First = name.Trim();
        }
        else if (!HasConflict)
        {
            HasConflict = !First.Equals(name, StringComparison.OrdinalIgnoreCase)
                && !First.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
