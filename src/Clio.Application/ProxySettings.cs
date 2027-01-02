using System.Net;
using System.Net.Sockets;

namespace Clio.Application;

/// <summary>IP 位址的固定寫法。IPv4-mapped IPv6 一律轉為 IPv4，比對與顯示因此一致。不查詢 DNS。</summary>
public static class IpText
{
    /// <summary>
    /// 只接受四段十進位的 IPv4，以及不含括號、連接埠與區域識別碼的 IPv6。
    /// 系統的解析會接受 <c>1</c>、<c>0x7f.1</c> 與 <c>[::1]:80</c>，因此先排除。
    /// </summary>
    public static bool TryParse(string? text, out IPAddress address)
    {
        address = IPAddress.None;
        if (string.IsNullOrEmpty(text) || text.AsSpan().ContainsAnyExcept("0123456789abcdefABCDEF:.")
            || !IPAddress.TryParse(text, out var parsed))
        {
            return false;
        }

        if (parsed.AddressFamily == AddressFamily.InterNetwork && parsed.ToString() != text)
        {
            return false;
        }

        address = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
        return true;
    }

    /// <summary>
    /// 解析 CIDR，例如 <c>10.0.0.0/8</c>。位址須為網段起點，<c>10.0.0.1/8</c> 視為輸入錯誤而不自動修正。
    /// IPv4-mapped 網段轉為對應的 IPv4 網段。
    /// </summary>
    public static bool TryParseNetwork(string? text, out IPNetwork network)
    {
        network = default;
        if (text?.Split('/') is not [var start, { Length: > 0 and <= 3 } length]
            || length.AsSpan().ContainsAnyExceptInRange('0', '9')
            || (length.Length > 1 && length[0] == '0')
            || !IPAddress.TryParse(start, out var written)
            || !TryParse(start, out var address))
        {
            return false;
        }

        // 已轉為 IPv4 時，長度同樣扣除前 96 位元。
        var prefix = int.Parse(length) - (written.IsIPv4MappedToIPv6 ? 96 : 0);
        if (prefix < 0 || !IPNetwork.TryParse($"{address}/{prefix}", out var parsed) || !parsed.BaseAddress.Equals(address))
        {
            return false;
        }

        network = parsed;
        return true;
    }
}

/// <summary>設定無法採用的原因。</summary>
public enum ProxySettingsErrorKind
{
    /// <summary>不是有效的 CIDR，或位址不是網段起點。</summary>
    InvalidNetwork,
    TooManyNetworks,

    /// <summary>空白、過長、含空白字元，或以 <c>#</c> 開頭。</summary>
    InvalidFieldName,
    TooManyFields,
}

/// <summary>一項設定錯誤。</summary>
/// <param name="Kind">原因。</param>
/// <param name="Index">輸入清單中的位置，從 0 開始。數量超過上限時為第一個超出的位置。</param>
public sealed record ProxySettingsError(ProxySettingsErrorKind Kind, int Index);

/// <summary>
/// 可信代理設定的不可變快照。只能經由 <see cref="TryCreate"/> 建立，內容必定有效。
/// 匯入開始後固定使用同一份，結果也以它判斷目前設定是否已經改變。
/// </summary>
public sealed class ProxySettings : IEquatable<ProxySettings>
{
    public const int MaxNetworks = 256;
    public const int MaxFields = 16;
    public const int MaxFieldNameLength = 128;

    /// <summary>轉送值的長度上限（字元）。</summary>
    public const int MaxForwardedLength = 2048;

    /// <summary>轉送鏈的位址數上限，不含直接連線的對端。</summary>
    public const int MaxHops = 32;

    /// <summary>預設值。不信任任何代理，所有轉送欄位都忽略。</summary>
    public static readonly ProxySettings Empty = new([], []);

    private ProxySettings(IPNetwork[] networks, string[] fields) =>
        (TrustedNetworks, ForwardedFields) = (Array.AsReadOnly(networks), Array.AsReadOnly(fields));

    /// <summary>可信代理的網段，已去重並以固定順序排列。</summary>
    public IReadOnlyList<IPNetwork> TrustedNetworks { get; }

    /// <summary>記錄 <c>X-Forwarded-For</c> 的 IIS 欄名，不分大小寫。同一段 <c>#Fields</c> 只能出現其中一個。</summary>
    public IReadOnlyList<string> ForwardedFields { get; }

    /// <summary>驗證並建立快照。任何一項無效就不建立，並列出全部錯誤。</summary>
    /// <returns>有錯誤時設定為 <see langword="null"/>。</returns>
    public static (ProxySettings? Settings, IReadOnlyList<ProxySettingsError> Errors) TryCreate(
        IEnumerable<string?> trustedNetworks, IEnumerable<string?> forwardedFields)
    {
        var errors = new List<ProxySettingsError>();
        var networks = new List<IPNetwork>();
        foreach (var (index, text) in trustedNetworks.Take(MaxNetworks + 1).Index())
        {
            if (index == MaxNetworks)
            {
                errors.Add(new(ProxySettingsErrorKind.TooManyNetworks, index));
            }
            else if (IpText.TryParseNetwork(text?.Trim(), out var network))
            {
                networks.Add(network);
            }
            else
            {
                errors.Add(new(ProxySettingsErrorKind.InvalidNetwork, index));
            }
        }

        var fields = new List<string>();
        foreach (var (index, text) in forwardedFields.Take(MaxFields + 1).Index())
        {
            if (index == MaxFields)
            {
                errors.Add(new(ProxySettingsErrorKind.TooManyFields, index));
            }
            else if (text?.Trim() is { Length: > 0 and <= MaxFieldNameLength } name
                && name[0] != '#' && !name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                fields.Add(name);
            }
            else
            {
                errors.Add(new(ProxySettingsErrorKind.InvalidFieldName, index));
            }
        }

        return errors.Count > 0
            ? (null, errors.AsReadOnly())
            : (new(
                [.. networks.Distinct().OrderBy(n => n.ToString(), StringComparer.Ordinal)],
                [.. fields.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]), []);
    }

    /// <summary>位址須先經 <see cref="IpText.TryParse"/> 正規化。</summary>
    public bool IsTrusted(IPAddress address)
    {
        foreach (var network in TrustedNetworks)
        {
            if (network.Contains(address))
            {
                return true;
            }
        }

        return false;
    }

    public bool Equals(ProxySettings? other) =>
        other is not null && TrustedNetworks.SequenceEqual(other.TrustedNetworks)
        && ForwardedFields.SequenceEqual(other.ForwardedFields, StringComparer.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as ProxySettings);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var network in TrustedNetworks)
        {
            hash.Add(network);
        }

        foreach (var field in ForwardedFields)
        {
            hash.Add(field, StringComparer.OrdinalIgnoreCase);
        }

        return hash.ToHashCode();
    }
}

/// <summary>保存使用者明確儲存的可信代理設定，只含網段與欄位映射。</summary>
public interface IProxySettingsStore
{
    /// <summary>沒有儲存過時傳回 <see cref="ProxySettings.Empty"/>。無法讀取或內容無效時擲出例外，不採用部分內容。</summary>
    Task<ProxySettings> LoadAsync(CancellationToken cancellationToken);

    /// <summary>取代全部設定。全部成功或維持原狀。</summary>
    Task SaveAsync(ProxySettings settings, CancellationToken cancellationToken);
}
