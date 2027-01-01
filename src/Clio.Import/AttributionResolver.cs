using Clio.Application;

namespace Clio.Import;

/// <summary>依固定優先順序判定主機與站台。不使用 <c>c-ip</c>、<c>cs-host</c> 或轉送標頭，也不查詢網路。</summary>
internal static class AttributionResolver
{
    /// <summary>匯入前的推估。主機：s-computername → 資料夾規則 → UNC → s-ip 對照 → 未指定。</summary>
    public static SourceAttribution Resolve(LogSource source, SourceObserver seen, SourceRules rules)
    {
        var candidates = Candidates(source, seen, rules);
        var rule = candidates.Rules.LastOrDefault();
        var (host, evidence, conflict) = source.DetectHost ? ResolveHost(source.FullPath, seen, rule?.Host) : (null, HostEvidence.None, false);
        var (site, fromRule) = candidates.Resolve(host, isHostManual: false, conflict);
        return new(rule?.Environment, host, site, evidence, conflict, seen.Site.HasConflict, fromRule);
    }

    /// <summary>目前已讀取內容的站台依據。</summary>
    public static SiteCandidates Candidates(LogSource source, SourceObserver seen, SourceRules rules) => new(
        seen.Site.Single,
        seen.Site.HasConflict,
        SiteFolder(source.Folder),
        ResolveHost(source.FullPath, seen, ruleHost: null).Host,
        rules.Folders.Where(r => r.Folder.Equals(source.Folder, StringComparison.OrdinalIgnoreCase)).ToArray());

    /// <summary>
    /// 讀完整個檔案後核對使用者確認過的歸屬。手動值優先，只補上衝突標記。
    /// 其餘只由相同或更強的依據取代，同一依據互相矛盾時改為未指定。站台依核對後的主機重新判定。
    /// </summary>
    public static SourceAttribution Confirm(LogSource source, SourceObserver seen, SourceRules rules)
    {
        var confirmed = source.Attribution;
        var (host, evidence, conflict) = ResolveHost(source.FullPath, seen, ruleHost: null);

        // 已採用資料夾規則或 UNC 時，較弱的 s-ip 對照不參與判斷，包含它的衝突。
        var relevant = conflict ? seen.Computer.HasConflict || confirmed.Evidence >= HostEvidence.ServerIpMap : evidence <= confirmed.Evidence;
        if (confirmed.Evidence == HostEvidence.Manual || !source.DetectHost)
        {
            confirmed = confirmed with { HasConflict = confirmed.HasConflict || conflict };
        }
        else if (relevant)
        {
            confirmed = confirmed with { Host = host, Evidence = evidence, HasConflict = conflict };
        }

        confirmed = confirmed with { HasSiteConflict = confirmed.HasSiteConflict || seen.Site.HasConflict };
        if (source.IsSiteManual)
        {
            return confirmed with { IsSiteFromRule = false };
        }

        var (site, fromRule) = Candidates(source, seen, rules)
            .Resolve(confirmed.Host, confirmed.Evidence == HostEvidence.Manual, confirmed.HasConflict);
        // 沒有任何依據時保留確認過的名稱，但不保留已不適用的規則。
        return site is null && !seen.Site.HasConflict && !confirmed.IsSiteFromRule
            ? confirmed
            : confirmed with { Site = site, IsSiteFromRule = fromRule };
    }

    private static (string? Host, HostEvidence Evidence, bool HasConflict) ResolveHost(string fullPath, SourceObserver seen, string? ruleHost)
    {
        if (seen.Computer.First is { } computer)
        {
            return seen.Computer.HasConflict ? (null, HostEvidence.None, true) : (computer, HostEvidence.ComputerName, false);
        }

        if (ruleHost is not null)
        {
            return (ruleHost, HostEvidence.FolderRule, false);
        }

        if (UncServer(fullPath) is { } server)
        {
            return (server, HostEvidence.UncServer, false);
        }

        return seen.MappedHost.HasConflict ? (null, HostEvidence.None, true)
            : seen.MappedHost.First is { } mapped ? (mapped, HostEvidence.ServerIpMap, false)
            : (null, HostEvidence.None, false);
    }

    /// <summary><c>\\伺服器\共用</c> 的伺服器名稱。<c>\\?\</c> 與 <c>\\.\</c> 是本機裝置路徑，不是伺服器。</summary>
    internal static string? UncServer(string path)
    {
        if (!path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var server = path[2..].Split('\\', 2)[0];
        return server is "" or "?" or "." ? null : server;
    }

    /// <summary>檔案直屬的 <c>W3SVC數字</c> 資料夾。</summary>
    internal static string? SiteFolder(string folder)
    {
        var name = folder[(folder.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length > 5
            && name.StartsWith("W3SVC", StringComparison.OrdinalIgnoreCase)
            && !name.AsSpan(5).ContainsAnyExceptInRange('0', '9')
            ? name
            : null;
    }
}
