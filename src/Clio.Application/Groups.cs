namespace Clio.Application;

/// <summary>分組的穩定識別。缺值為 <see langword="null"/>，不會與顯示用的「未指定」相同。</summary>
public abstract record GroupKey
{
    private GroupKey()
    {
    }

    /// <summary>以原字串區分的 URL。</summary>
    public sealed record Uri(string? Stem) : GroupKey
    {
        /// <summary>只取這一組的 URL 條件。</summary>
        public UriFilter ToFilter() => Stem is null ? UriFilter.Missing : UriFilter.Exactly(Stem);
    }

    /// <summary>環境與主機。名稱保留顯示用的大小寫，比對時不分大小寫。</summary>
    public sealed record Host(string? Environment, string? Name) : GroupKey
    {
        public string? Environment { get; } = SourceNames.Clean(Environment);

        public string? Name { get; } = SourceNames.Clean(Name);

        public bool Equals(Host? other) =>
            other is not null && SourceNames.Same(Environment, other.Environment) && SourceNames.Same(Name, other.Name);

        public override int GetHashCode() => HashCode.Combine(SourceNames.Hash(Environment), SourceNames.Hash(Name));
    }

    /// <summary>環境、主機與站台。比對方式與 <see cref="Host"/> 相同。</summary>
    public sealed record Site(string? Environment, string? HostName, string? Name) : GroupKey
    {
        public string? Environment { get; } = SourceNames.Clean(Environment);

        public string? HostName { get; } = SourceNames.Clean(HostName);

        public string? Name { get; } = SourceNames.Clean(Name);

        public bool Equals(Site? other) =>
            other is not null && SourceNames.Same(Environment, other.Environment)
            && SourceNames.Same(HostName, other.HostName) && SourceNames.Same(Name, other.Name);

        public override int GetHashCode() =>
            HashCode.Combine(SourceNames.Hash(Environment), SourceNames.Hash(HostName), SourceNames.Hash(Name));
    }
}

/// <summary>主機或站台群組的全部來源。</summary>
/// <param name="Key">群組識別。</param>
/// <param name="Order">最先匯入的來源在工作階段中的位置，從 0 開始。不受目前勾選影響。</param>
/// <param name="SourceIds">依匯入順序排列。套用時以 <see cref="SourceScope.Narrow"/> 收窄目前範圍。</param>
public sealed record SourceGroup(GroupKey Key, int Order, IReadOnlyList<int> SourceIds)
{
    /// <summary>建立時的唯讀快照，不隨傳入的清單改變，也不能以 <c>with</c> 取代。</summary>
    public IReadOnlyList<int> SourceIds { get; } = Array.AsReadOnly(SourceIds.ToArray());

    /// <summary>依已發布的歸屬分組，規則與來源樹相同，並依 <see cref="Order"/> 排列。</summary>
    /// <param name="sources"><see cref="SessionSummary.Sources"/>，依匯入順序排列。</param>
    /// <param name="dimension"><see cref="GroupDimension.Host"/> 或 <see cref="GroupDimension.Site"/>。</param>
    /// <param name="cancellationToken">讀取每個來源前檢查。</param>
    public static IReadOnlyList<SourceGroup> Create(
        IReadOnlyList<SourceSummary> sources, GroupDimension dimension, CancellationToken cancellationToken = default)
    {
        if (dimension is not (GroupDimension.Host or GroupDimension.Site))
        {
            throw new ArgumentOutOfRangeException(nameof(dimension));
        }

        // 逐層分組，大小寫不同時與來源樹採用同一個名稱。
        var groups =
            from environment in sources.Index().GroupBy(s => Environment(s.Item), SourceNames.Comparer)
            from host in environment.GroupBy(s => SourceNames.Clean(s.Item.Attribution.Host), SourceNames.Comparer)
            from members in dimension == GroupDimension.Host
                ? [(Key: (GroupKey)new GroupKey.Host(environment.Key, host.Key), Sources: host.ToList())]
                : host.GroupBy(s => SourceNames.Clean(s.Item.Attribution.Site), SourceNames.Comparer)
                    .Select(site => (Key: (GroupKey)new GroupKey.Site(environment.Key, host.Key, site.Key), Sources: site.ToList()))
            orderby members.Sources[0].Index
            select new SourceGroup(members.Key, members.Sources[0].Index, [.. members.Sources.Select(s => s.Item.SourceId)]);
        return [.. groups];

        string? Environment(SourceSummary source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return SourceNames.Clean(source.Attribution.Environment);
        }
    }
}

/// <summary>環境、主機與站台名稱的共用比對規則。</summary>
public static class SourceNames
{
    /// <summary>去除首尾空白，空字串視為缺值。</summary>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    internal static bool Same(string? left, string? right) => Comparer.Equals(left, right);

    internal static int Hash(string? value) => value is null ? 0 : Comparer.GetHashCode(value);
}
