using System.Net;
using Clio.Application;
using Clio.W3c;

namespace Clio.Import;

/// <summary>
/// 在套用遮罩前，從原始值衍生要保存的結構化資訊。原始值只在這裡使用，不寫入暫存、例外或診斷。
/// 欄位對應在每段 <c>#Fields</c> 重新判斷。
/// </summary>
internal sealed class ContextDeriver(ProxySettings settings, IDeviceDetector detector)
{
    /// <summary>同一份 Log 的 User-Agent 大多重複。只在匯入一個檔案期間保留，滿了就清空。</summary>
    private const int MaxCachedDevices = 1024;

    /// <summary>過長的值不保留，讓快取的記憶體有上限。</summary>
    private const int MaxCachedLength = 2048;

    private readonly Dictionary<string, DeviceInfo> _devices = new(StringComparer.Ordinal);
    private IReadOnlyList<string>? _names;
    private string? _field;
    private OriginUnknownReason _noField;

    public RequestContext Derive(W3cLogEntry entry)
    {
        if (!ReferenceEquals(entry.FieldNames, _names))
        {
            _names = entry.FieldNames;
            MapField();
        }

        return new(Origin(entry))
        {
            Device = Device(entry.GetValue("cs(User-Agent)")),
            Referer = RefererParser.Parse(entry.GetValue("cs(Referer)")),
        };
    }

    private DeviceInfo Device(string? userAgent)
    {
        if (userAgent is null)
        {
            return DeviceInfo.Missing;
        }

        if (_devices.TryGetValue(userAgent, out var device))
        {
            return device;
        }

        device = detector.Detect(userAgent);
        if (userAgent.Length <= MaxCachedLength)
        {
            if (_devices.Count == MaxCachedDevices)
            {
                _devices.Clear();
            }

            _devices.Add(userAgent, device);
        }

        return device;
    }

    private void MapField()
    {
        string[] found = [.. _names!.Where(n => settings.ForwardedFields.Contains(n, StringComparer.OrdinalIgnoreCase))];
        _field = found is [var single] ? single : null;
        _noField = settings.ForwardedFields.Count == 0 ? OriginUnknownReason.ForwardedFieldNotConfigured
            : found.Length == 0 ? OriginUnknownReason.ForwardedFieldMissing
            : OriginUnknownReason.ForwardedFieldDuplicated;
    }

    private ClientOrigin Origin(W3cLogEntry entry)
    {
        if (entry.GetValue("c-ip") is not { } clientIp)
        {
            return ClientOrigin.Unknown(null, OriginUnknownReason.PeerMissing);
        }

        if (!IpText.TryParse(WithoutZone(clientIp), out var peer))
        {
            return ClientOrigin.Unknown(null, OriginUnknownReason.PeerInvalid);
        }

        // 對端不可信時，轉送欄位可能是偽造的，因此完全不讀取。
        if (!settings.IsTrusted(peer))
        {
            return ClientOrigin.Direct(peer);
        }

        if (_field is null)
        {
            return ClientOrigin.Unknown(peer, _noField);
        }

        var (hops, problem) = ForwardedChain.Parse(entry.GetValue(_field));
        if (problem is { } reason)
        {
            return ClientOrigin.Unknown(peer, reason);
        }

        // 每個代理把它看到的對端加在右側。由右往左，可信代理寫入的內容才可信，遇到第一個不可信位址即停止。
        // 更左側的內容可能由該來源自行填寫，不採用。
        for (var index = hops.Count - 1; index >= 0; index--)
        {
            if (!settings.IsTrusted(hops[index]))
            {
                return ClientOrigin.Forwarded(peer, hops[index]);
            }
        }

        return ClientOrigin.Unknown(peer, OriginUnknownReason.AllHopsTrusted);
    }

    /// <summary>IIS 對連結本機位址記錄 <c>fe80::1%12</c>。識別碼只在該主機有意義，比對網段時略過。</summary>
    private static string WithoutZone(string address)
    {
        var index = address.IndexOf('%');
        return index > 0 && address.Contains(':') && index < address.Length - 1
            && !address.AsSpan(index + 1).ContainsAnyExceptInRange('0', '9')
            ? address[..index]
            : address;
    }
}

/// <summary>把 <c>X-Forwarded-For</c> 拆成位址。整條鏈有任何一項無效就不採用。</summary>
internal static class ForwardedChain
{
    /// <returns>由左至右的位址，也就是由用戶端到最近的代理。無法採用時只有原因。</returns>
    public static (IReadOnlyList<IPAddress> Hops, OriginUnknownReason? Problem) Parse(string? value)
    {
        if (value is null)
        {
            return ([], OriginUnknownReason.ForwardedValueMissing);
        }

        // 先檢查大小，再配置各節點。
        if (value.Length > ProxySettings.MaxForwardedLength)
        {
            return ([], OriginUnknownReason.ForwardedValueTooLong);
        }

        if (value.AsSpan().Count(',') >= ProxySettings.MaxHops)
        {
            return ([], OriginUnknownReason.TooManyHops);
        }

        var parts = value.Split(',');
        var hops = new IPAddress[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            // IIS 以 + 取代記錄值中的空白，位址本身不會含有 +。
            var text = parts[index].Trim(' ', '+', '\t');
            if (text.Length == 0)
            {
                return ([], OriginUnknownReason.EmptyHop);
            }

            if (!IpText.TryParse(text, out hops[index]))
            {
                return ([], OriginUnknownReason.InvalidHop);
            }
        }

        return (hops, null);
    }
}
