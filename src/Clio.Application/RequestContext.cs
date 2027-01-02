using System.Net;

namespace Clio.Application;

/// <summary>來源的判讀依據。數值會寫入暫存。</summary>
public enum OriginEvidence
{
    /// <summary>無法判讀，原因見 <see cref="ClientOrigin.UnknownReason"/>。</summary>
    Unknown,

    /// <summary>對端不在可信網段，對端即為來源。轉送欄位一律忽略。</summary>
    DirectPeer,

    /// <summary>對端可信，來源由轉送鏈推估。</summary>
    ForwardedChain,
}

/// <summary>來源未知的原因。數值會寫入暫存。</summary>
public enum OriginUnknownReason
{
    /// <summary>沒有 <c>c-ip</c> 欄位，或值為 <c>-</c>。</summary>
    PeerMissing,

    /// <summary><c>c-ip</c> 不是有效的 IP。</summary>
    PeerInvalid,

    /// <summary>對端可信，但沒有設定轉送欄位。</summary>
    ForwardedFieldNotConfigured,

    /// <summary>這一段 <c>#Fields</c> 沒有設定中的轉送欄位。</summary>
    ForwardedFieldMissing,

    /// <summary>這一段 <c>#Fields</c> 有多個設定中的轉送欄位。</summary>
    ForwardedFieldDuplicated,

    /// <summary>轉送欄位的值為 <c>-</c>。</summary>
    ForwardedValueMissing,

    /// <summary>超過 <see cref="ProxySettings.MaxForwardedLength"/>。</summary>
    ForwardedValueTooLong,

    /// <summary>超過 <see cref="ProxySettings.MaxHops"/>。</summary>
    TooManyHops,

    /// <summary>轉送鏈有空節點。</summary>
    EmptyHop,

    /// <summary>轉送鏈有無效的 IP。</summary>
    InvalidHop,

    /// <summary>轉送鏈的位址全部可信，找不到外部來源。</summary>
    AllHopsTrusted,

    /// <summary>轉送鏈有效，但尚未逐跳判讀。004B 完成後不再產生。</summary>
    ChainNotEvaluated,
}

/// <summary>
/// 對端與推估來源。位址為 <see cref="IpText"/> 的固定寫法，未解析的原始 <c>c-ip</c> 另存於 <see cref="RequestDetail.ClientIp"/>。
/// 只能由下列方法建立，來源、依據與原因因此不會互相矛盾。
/// </summary>
public sealed record ClientOrigin
{
    private ClientOrigin(IPAddress? peer, IPAddress? source, OriginEvidence evidence, OriginUnknownReason? reason) =>
        (Peer, Source, Evidence, UnknownReason) = (Text(peer), Text(source), evidence, reason);

    /// <summary>IIS 觀察到的對端。<c>c-ip</c> 缺少或無效時為 <see langword="null"/>。</summary>
    public string? Peer { get; }

    /// <summary>直接或推估的來源。未知時為 <see langword="null"/>。</summary>
    public string? Source { get; }

    public OriginEvidence Evidence { get; }

    /// <summary>只有 <see cref="OriginEvidence.Unknown"/> 時才有值。</summary>
    public OriginUnknownReason? UnknownReason { get; }

    public static ClientOrigin Direct(IPAddress peer) => new(peer, peer, OriginEvidence.DirectPeer, null);

    public static ClientOrigin Forwarded(IPAddress peer, IPAddress source) => new(peer, source, OriginEvidence.ForwardedChain, null);

    /// <param name="peer">只有原因是對端缺少或無效時為 <see langword="null"/>。</param>
    /// <param name="reason">未知原因。</param>
    public static ClientOrigin Unknown(IPAddress? peer, OriginUnknownReason reason)
    {
        if (!Enum.IsDefined(reason)
            || (peer is null) != (reason is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid))
        {
            throw new ArgumentException("未知原因與對端不符。", nameof(reason));
        }

        return new(peer, null, OriginEvidence.Unknown, reason);
    }

    private static string? Text(IPAddress? address) => (address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address)?.ToString();
}

/// <summary>衍生值的狀態。數值會寫入暫存。</summary>
public enum DerivedState
{
    /// <summary>這個版本尚未判讀。</summary>
    NotDerived,

    /// <summary>沒有此欄位，或值為 <c>-</c>。</summary>
    Missing,

    /// <summary>有值，但無法辨識或格式不符。</summary>
    Unknown,

    /// <summary>已辨識。</summary>
    Known,
}

/// <summary>裝置類別。數值會寫入暫存。</summary>
public enum DeviceKind
{
    Desktop,
    Phone,
    Tablet,
    Bot,
}

/// <summary>由 User-Agent 推估的裝置，由 004C 填入。不保存 User-Agent 原文。</summary>
public sealed record DeviceInfo
{
    /// <summary>名稱的長度上限，避免誤存整段 User-Agent。</summary>
    public const int MaxNameLength = 40;

    public static readonly DeviceInfo NotDerived = new(DerivedState.NotDerived, null, null, null);
    public static readonly DeviceInfo Missing = new(DerivedState.Missing, null, null, null);
    public static readonly DeviceInfo Unknown = new(DerivedState.Unknown, null, null, null);

    private DeviceInfo(DerivedState state, string? browser, string? operatingSystem, DeviceKind? kind) =>
        (State, Browser, OperatingSystem, Kind) = (state, browser, operatingSystem, kind);

    public DerivedState State { get; }

    public string? Browser { get; }

    public string? OperatingSystem { get; }

    public DeviceKind? Kind { get; }

    /// <summary>至少辨識出一項。其餘無法辨識的項目為 <see langword="null"/>。</summary>
    public static DeviceInfo Known(string? browser, string? operatingSystem, DeviceKind? kind)
    {
        if ((browser is null && operatingSystem is null && kind is null)
            || browser is { Length: 0 or > MaxNameLength } || operatingSystem is { Length: 0 or > MaxNameLength }
            || (kind is { } value && !Enum.IsDefined(value)))
        {
            throw new ArgumentException("沒有可用的裝置資訊，或名稱長度無效。");
        }

        return new(DerivedState.Known, browser, operatingSystem, kind);
    }
}

/// <summary>由 Referer 取出的來源站點，由 004C 填入。不保存帳密、路徑、查詢與片段。</summary>
public sealed record RefererInfo
{
    public static readonly RefererInfo NotDerived = new(DerivedState.NotDerived, null);
    public static readonly RefererInfo Missing = new(DerivedState.Missing, null);
    public static readonly RefererInfo Unknown = new(DerivedState.Unknown, null);

    private RefererInfo(DerivedState state, string? site) => (State, Site) = (state, site);

    public DerivedState State { get; }

    /// <summary>scheme 與 host，非預設 port 時加上 port，例如 <c>https://example.test:8443</c>。</summary>
    public string? Site { get; }

    /// <param name="site">只含 http 或 https 的站點。含有其他部分時拒絕，例外訊息不含內容。</param>
    public static RefererInfo Known(string site) =>
        Uri.TryCreate(site, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) == site
            ? new(DerivedState.Known, site)
            : throw new ArgumentException("來源站點只能包含 scheme、host 與非預設 port。", nameof(site));
}

/// <summary>匯入時由原始欄位衍生的最少資訊，與原始欄位的遮罩互不影響。</summary>
public sealed record RequestContext(ClientOrigin Origin)
{
    /// <summary>沒有可用的對端，也沒有其他判讀。</summary>
    public static readonly RequestContext None = new(ClientOrigin.Unknown(null, OriginUnknownReason.PeerMissing));

    public DeviceInfo Device { get; init; } = DeviceInfo.NotDerived;

    public RefererInfo Referer { get; init; } = RefererInfo.NotDerived;
}
