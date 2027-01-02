using System.Globalization;
using Clio.Application;

namespace Clio.Presentation;

/// <summary>來源、裝置與位置的判讀結果轉為畫面文字。</summary>
internal static class SourceText
{
    public const string UnknownSource = "未知";
    public const string NotRecognized = "無法辨識";
    public const string NotDerived = "未判讀";

    public static string Peer(ClientOrigin origin) =>
        origin.Peer ?? (origin.UnknownReason == OriginUnknownReason.PeerInvalid ? "不是有效的 IP" : DisplayText.NotRecorded);

    public static string Evidence(ClientOrigin origin) => origin.Evidence switch
    {
        OriginEvidence.DirectPeer => "對端不是可信代理，直接採用對端",
        OriginEvidence.ForwardedChain => "對端是可信代理，由轉送欄位推估",
        _ => origin.UnknownReason switch
        {
            OriginUnknownReason.PeerMissing => "沒有記錄對端 IP",
            OriginUnknownReason.PeerInvalid => "對端不是有效的 IP",
            OriginUnknownReason.ForwardedFieldNotConfigured => "對端是可信代理，但沒有設定轉送欄位",
            OriginUnknownReason.ForwardedFieldMissing => "對端是可信代理，但記錄沒有設定的轉送欄位",
            OriginUnknownReason.ForwardedFieldDuplicated => "對端是可信代理，但記錄有多個設定的轉送欄位",
            OriginUnknownReason.ForwardedValueMissing => "對端是可信代理，但轉送欄位沒有值",
            OriginUnknownReason.ForwardedValueTooLong => "對端是可信代理，但轉送欄位過長",
            OriginUnknownReason.TooManyHops => "對端是可信代理，但轉送的位址過多",
            OriginUnknownReason.EmptyHop => "對端是可信代理，但轉送欄位有空白的位址",
            OriginUnknownReason.InvalidHop => "對端是可信代理，但轉送欄位有無效的 IP",
            OriginUnknownReason.AllHopsTrusted => "轉送的位址全部是可信代理，找不到外部來源",
            _ => "無法判讀",
        },
    };

    /// <param name="state">整體的辨識狀態。</param>
    /// <param name="value">已辨識時的其中一項，該項無法辨識時為 <see langword="null"/>。</param>
    public static string Derived(DerivedState state, string? value) => state switch
    {
        DerivedState.Missing => DisplayText.NotRecorded,
        DerivedState.Known => value ?? NotRecognized,
        DerivedState.Unknown => NotRecognized,
        _ => NotDerived,
    };

    public static string? Device(DeviceKind? kind) => kind switch
    {
        DeviceKind.Desktop => "桌上型或筆記型電腦",
        DeviceKind.Phone => "手機",
        DeviceKind.Tablet => "平板",
        DeviceKind.Bot => "爬蟲或程式",
        _ => null,
    };

    public static string Location(GeoLocation location) => location.State switch
    {
        GeoState.Disabled => "未啟用地理資料庫",
        GeoState.SourceUnknown => "來源未知，沒有查詢",
        GeoState.InvalidAddress => "不是有效的 IP，沒有查詢",
        GeoState.PrivateAddress => "私有網段，沒有查詢",
        GeoState.ReservedAddress => "保留網段，沒有查詢",
        GeoState.NotFound => "資料庫沒有這個位址的位置",
        GeoState.Failed => "無法查詢，資料庫可能已損壞",
        _ => string.Join("，", new[] { Country(location), location.Region }.OfType<string>()),
    };

    private static string? Country(GeoLocation location) =>
        location is { Country: { } name, CountryCode: { } code } ? $"{name}（{code}）" : location.Country ?? location.CountryCode;

    public static string Database(GeoDatabaseInfo database) =>
        $"{database.Type}，{database.BuiltAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    public static string Failure(GeoOpenFailure failure) => failure switch
    {
        GeoOpenFailure.FileNotFound => "找不到檔案。",
        GeoOpenFailure.AccessDenied => "沒有讀取權限。",
        GeoOpenFailure.TooLarge => "檔案超過 1 GB。",
        GeoOpenFailure.InvalidFormat => "不是 MaxMind DB 格式（.mmdb），或檔案已損壞。",
        GeoOpenFailure.UnsupportedType => "這不是國家或城市資料庫。",
        _ => "無法讀取檔案。",
    };
}
