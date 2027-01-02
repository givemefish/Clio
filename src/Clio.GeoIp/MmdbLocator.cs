using System.Net;
using Clio.Application;
using MaxMind.Db;

namespace Clio.GeoIp;

/// <summary>
/// 以 MaxMind DB 格式的檔案查詢。啟用時把整個檔案讀入記憶體並立即關閉檔案，
/// 因此使用者可隨時更新或刪除檔案，Windows 也不會鎖定它。
/// </summary>
public sealed class MmdbLocator : IGeoLocator
{
    /// <summary>檔案大小上限。常見的城市資料庫約為 60 至 130 MB。</summary>
    internal const long MaxFileLength = 1024L * 1024 * 1024;

    /// <summary>啟用時試讀的筆數，用來找出明顯的損壞。</summary>
    private const int ProbeCount = 1000;

    private const int MaxTextLength = 200;

    /// <summary>保護 <see cref="_open"/>。單次查詢只讀記憶體，持有時間很短。</summary>
    private readonly Lock _gate = new();

    /// <summary>啟用與停用依序進行。</summary>
    private readonly SemaphoreSlim _switching = new(1, 1);

    private (Reader Reader, GeoDatabaseInfo Info)? _open;
    private bool _disposed;

    public GeoDatabaseInfo? Current
    {
        get
        {
            lock (_gate)
            {
                return _open?.Info;
            }
        }
    }

    public async Task<GeoOpenResult> OpenAsync(string path, CancellationToken cancellationToken)
    {
        await _switching.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await Task.Run(() => Open(path, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _switching.Release();
        }
    }

    public async Task CloseAsync()
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            Replace(null);
        }
        finally
        {
            _switching.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            Replace(null);
        }
        finally
        {
            _switching.Release();
        }
    }

    public Task<GeoLocation> LocateAsync(ClientOrigin origin, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<GeoLocation>(cancellationToken)
            : Task.FromResult(Locate(origin));

    private GeoLocation Locate(ClientOrigin origin)
    {
        lock (_gate)
        {
            if (_open is not { } open)
            {
                return GeoLocation.Without(GeoState.Disabled);
            }

            if (!IpText.TryParse(origin.Source, out var address))
            {
                return GeoLocation.Without(
                    origin.UnknownReason == OriginUnknownReason.PeerInvalid ? GeoState.InvalidAddress : GeoState.SourceUnknown);
            }

            if (AddressRanges.Classify(address) is { } state)
            {
                return GeoLocation.Without(state);
            }

            // 只有 IPv4 的資料庫遇到 IPv6 會擲出例外，這不是損壞。
            if (open.Info.IpVersion == 4 && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                return GeoLocation.Without(GeoState.NotFound);
            }

            try
            {
                return ToLocation(open.Reader.Find<GeoRecord>(address));
            }
            catch (Exception exception) when (IsDamaged(exception))
            {
                return GeoLocation.Without(GeoState.Failed);
            }
        }
    }

    private GeoOpenResult Open(string path, CancellationToken cancellationToken)
    {
        Reader? reader = null;
        try
        {
            using (var file = new CancelableFile(path, cancellationToken))
            {
                if (file.Length > MaxFileLength)
                {
                    return GeoOpenResult.Failed(GeoOpenFailure.TooLarge);
                }

                reader = new Reader(file);
            }

            var info = Describe(reader.Metadata);
            if (info is null)
            {
                return GeoOpenResult.Failed(GeoOpenFailure.UnsupportedType);
            }

            foreach (var _ in reader.FindAll<GeoRecord>().Take(ProbeCount))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            cancellationToken.ThrowIfCancellationRequested();
            Replace((reader, info));
            reader = null;
            return GeoOpenResult.Opened(info);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return GeoOpenResult.Failed(GeoOpenFailure.FileNotFound);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return GeoOpenResult.Failed(GeoOpenFailure.AccessDenied);
        }
        catch (IOException exception) when (!IsDamaged(exception))
        {
            return GeoOpenResult.Failed(GeoOpenFailure.ReadFailure);
        }
        catch (Exception exception) when (IsDamaged(exception))
        {
            return GeoOpenResult.Failed(GeoOpenFailure.InvalidFormat);
        }
        finally
        {
            reader?.Dispose();
        }
    }

    private void Replace((Reader, GeoDatabaseInfo)? next)
    {
        Reader? old;
        lock (_gate)
        {
            old = _open?.Reader;
            _open = next;
        }

        old?.Dispose();
    }

    /// <summary>
    /// 檔案內容不受信任，損壞時套件可能擲出各種例外。除了取消、記憶體不足與讀取錯誤，一律視為損壞。例外訊息不向外傳遞。
    /// </summary>
    private static bool IsDamaged(Exception exception) =>
        exception is InvalidDatabaseException or EndOfStreamException
        or not (OperationCanceledException or OutOfMemoryException or IOException or UnauthorizedAccessException);

    private static GeoLocation ToLocation(GeoRecord? record) => GeoLocation.Found(
        Clean(record?.Country?.IsoCode), record?.Country?.Name, record?.Subdivisions?.FirstOrDefault()?.Name);

    /// <returns>不是國家或城市資料庫時為 <see langword="null"/>。</returns>
    private static GeoDatabaseInfo? Describe(Metadata metadata)
    {
        if (metadata.BinaryFormatMajorVersion != 2 || metadata.IPVersion is not (4 or 6) || Clean(metadata.DatabaseType) is not { } type)
        {
            throw new InvalidDatabaseException("不支援的版本。");
        }

        if (!type.Contains("Country", StringComparison.OrdinalIgnoreCase) && !type.Contains("City", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // 檔案可以省略說明，套件此時傳回 null。
        var descriptions = metadata.Description as IDictionary<string, string> ?? new Dictionary<string, string>();
        var description = descriptions.TryGetValue("en", out var english) ? english : descriptions.Values.FirstOrDefault();
        return new(type, new(DateTime.SpecifyKind(metadata.BuildDate, DateTimeKind.Utc)), metadata.IPVersion, Clean(description), LicenseOf(type));
    }

    private static GeoLicense? LicenseOf(string type) =>
        type.StartsWith("GeoLite", StringComparison.OrdinalIgnoreCase) ? new(
            "MaxMind",
            "This product includes GeoLite Data created by MaxMind, available from https://www.maxmind.com",
            "GeoLite 使用者條款。須標示來源，新版發布後 30 天內須停用並銷毀舊版。",
            "https://www.maxmind.com/en/geolite/eula")
        : type.StartsWith("GeoIP", StringComparison.OrdinalIgnoreCase) ? new(
            "MaxMind", "MaxMind GeoIP", "商業授權，依你與 MaxMind 的合約使用。", "https://www.maxmind.com")
        : type.StartsWith("DBIP", StringComparison.OrdinalIgnoreCase) && type.Contains("Lite", StringComparison.OrdinalIgnoreCase) ? new(
            "DB-IP", "IP Geolocation by DB-IP (https://db-ip.com)", "CC BY 4.0，須標示來源。", "https://db-ip.com/db/lite.php")
        : null;

    /// <summary>移除控制字元並限制長度，避免異常檔案影響畫面。</summary>
    internal static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var clean = new string([.. text.Where(c => !char.IsControl(c)).Take(MaxTextLength)]).Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>讀取套件以 <see cref="CopyTo"/> 取得整個檔案。在此分段複製並檢查取消，讓大型檔案可以中途停止。</summary>
    private sealed class CancelableFile(string path, CancellationToken cancellationToken)
        : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)
    {
        public override void CopyTo(Stream destination, int bufferSize)
        {
            var buffer = new byte[bufferSize];
            int count;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                count = Read(buffer);
                destination.Write(buffer.AsSpan(0, count));
            }
            while (count > 0);
        }
    }
}

/// <summary>只讀取國家與第一層行政區。城市與座標不解碼。</summary>
internal sealed class GeoRecord
{
    [MapKey("country")]
    public GeoPlace? Country { get; init; }

    [MapKey("subdivisions")]
    public IReadOnlyList<GeoPlace>? Subdivisions { get; init; }
}

internal sealed class GeoPlace
{
    [MapKey("iso_code")]
    public string? IsoCode { get; init; }

    [MapKey("names")]
    public IReadOnlyDictionary<string, string>? Names { get; init; }

    /// <summary>各資料庫都提供英文。沒有時採用第一個名稱。</summary>
    public string? Name => MmdbLocator.Clean(Names is null ? null : Names.TryGetValue("en", out var name) ? name : Names.Values.FirstOrDefault());
}
