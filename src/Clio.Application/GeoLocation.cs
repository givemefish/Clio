namespace Clio.Application;

/// <summary>位置查詢的狀態。除了 <see cref="Found"/> 都沒有位置。</summary>
public enum GeoState
{
    /// <summary>沒有啟用資料庫。</summary>
    Disabled,

    /// <summary>判讀後的來源未知，原因見 <see cref="ClientOrigin.UnknownReason"/>。</summary>
    SourceUnknown,

    /// <summary><c>c-ip</c> 不是有效的 IP。</summary>
    InvalidAddress,

    /// <summary>私有網段，不查詢。</summary>
    PrivateAddress,

    /// <summary>本機、連結本機、文件範例、群播等保留網段，不查詢。</summary>
    ReservedAddress,

    /// <summary>資料庫沒有這個位址，或沒有它的國家與地區。</summary>
    NotFound,

    /// <summary>資料庫內容損壞，無法讀取這一筆。</summary>
    Failed,

    Found,
}

/// <summary>一次查詢的結果。位置是依 IP 推估的粗略範圍，不代表使用者的實際所在地。</summary>
public sealed record GeoLocation
{
    private GeoLocation(GeoState state, string? countryCode, string? country, string? region) =>
        (State, CountryCode, Country, Region) = (state, countryCode, country, region);

    public GeoState State { get; }

    /// <summary>ISO 3166-1 代碼，例如 <c>TW</c>。</summary>
    public string? CountryCode { get; }

    /// <summary>資料庫提供的國家名稱。</summary>
    public string? Country { get; }

    /// <summary>第一層行政區。國家資料庫沒有此資料。不提供城市與座標。</summary>
    public string? Region { get; }

    /// <summary>沒有位置的結果。</summary>
    public static GeoLocation Without(GeoState state) => state != GeoState.Found && Enum.IsDefined(state)
        ? new(state, null, null, null)
        : throw new ArgumentOutOfRangeException(nameof(state));

    /// <summary>至少有一項才算找到。</summary>
    public static GeoLocation Found(string? countryCode, string? country, string? region) =>
        countryCode is null && country is null && region is null
            ? Without(GeoState.NotFound)
            : new(GeoState.Found, countryCode, country, region);
}

/// <summary>使用中的資料庫。文字來自檔案，只供顯示。</summary>
/// <param name="Type">檔案宣告的類型，例如 <c>GeoLite2-City</c>。</param>
/// <param name="BuiltAt">建置時間（UTC），作為資料版本。</param>
/// <param name="IpVersion">4 或 6。為 4 時查不到 IPv6。</param>
/// <param name="Description">檔案內的說明。</param>
/// <param name="License">依類型推知的來源與授權提示。未知的資料庫為 <see langword="null"/>，須由使用者自行確認。</param>
public sealed record GeoDatabaseInfo(string Type, DateTimeOffset BuiltAt, int IpVersion, string? Description, GeoLicense? License);

/// <summary>資料來源與授權提示，不構成法律意見。</summary>
/// <param name="Provider">提供者。</param>
/// <param name="Attribution">建議顯示的來源標示。</param>
/// <param name="Terms">授權重點。</param>
/// <param name="Url">提供者的說明頁。程式不會自行連線。</param>
public sealed record GeoLicense(string Provider, string Attribution, string Terms, string Url);

/// <summary>無法啟用資料庫的原因。</summary>
public enum GeoOpenFailure
{
    FileNotFound,
    AccessDenied,

    /// <summary>其他讀取錯誤，例如檔案正由其他程式獨占。</summary>
    ReadFailure,
    TooLarge,

    /// <summary>不是 MaxMind DB 格式，或內容損壞。</summary>
    InvalidFormat,

    /// <summary>格式正確，但不是國家或城市資料庫。</summary>
    UnsupportedType,
}

/// <summary>啟用資料庫的結果，兩者必有其一。</summary>
public sealed record GeoOpenResult
{
    private GeoOpenResult(GeoDatabaseInfo? database, GeoOpenFailure? failure) => (Database, Failure) = (database, failure);

    public GeoDatabaseInfo? Database { get; }

    public GeoOpenFailure? Failure { get; }

    public static GeoOpenResult Opened(GeoDatabaseInfo database) => new(database, null);

    public static GeoOpenResult Failed(GeoOpenFailure failure) => new(null, failure);
}

/// <summary>記住使用者啟用的資料庫檔，只含本機路徑。</summary>
public interface IGeoSettingsStore
{
    /// <summary>沒有啟用過或已停用時傳回 <see langword="null"/>。無法讀取時擲出例外。</summary>
    Task<string?> LoadAsync(CancellationToken cancellationToken);

    /// <param name="path"><see langword="null"/> 表示停用。</param>
    /// <param name="cancellationToken">取消時原設定不變。</param>
    Task SaveAsync(string? path, CancellationToken cancellationToken);
}

/// <summary>
/// 離線查詢來源 IP 的粗略位置。預設停用，只使用使用者指定的本機檔案，不下載資料庫，也不傳送 IP。
/// 可由多個執行緒同時使用，與匯入及工作階段無關。釋放後等同停用。
/// </summary>
public interface IGeoLocator : IAsyncDisposable
{
    /// <summary>使用中的資料庫。停用時為 <see langword="null"/>。</summary>
    GeoDatabaseInfo? Current { get; }

    /// <summary>
    /// 驗證並改用指定的資料庫。同一路徑也會重新讀取。失敗或取消時沿用原本的資料庫。
    /// </summary>
    Task<GeoOpenResult> OpenAsync(string path, CancellationToken cancellationToken);

    /// <summary>停用並釋放資源。</summary>
    Task CloseAsync();

    /// <summary>查詢判讀後的 <see cref="ClientOrigin.Source"/>，不查詢對端。</summary>
    Task<GeoLocation> LocateAsync(ClientOrigin origin, CancellationToken cancellationToken);
}
