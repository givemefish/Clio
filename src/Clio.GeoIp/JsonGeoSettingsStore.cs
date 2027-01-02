using System.Text.Json;
using Clio.Application;

namespace Clio.GeoIp;

/// <summary>把啟用的資料庫位置保存在使用者設定資料夾的 JSON 檔。停用時刪除該檔。</summary>
/// <param name="filePath">設定檔，例如 <c>%LOCALAPPDATA%\Clio\geoip.json</c>。首次啟用時才建立。</param>
public sealed class JsonGeoSettingsStore(string filePath) : IGeoSettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed record Document(string? DatabasePath);

    public async Task<string?> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var text = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<Document>(text, Json) is { DatabasePath: { } path } && !string.IsNullOrWhiteSpace(path)
                ? path
                : throw new InvalidDataException("地理資料庫設定的內容無效。");
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(string? path, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (path is null)
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }

                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);

            // 先寫完暫存檔再取代，中途失敗時原檔不變。
            var temporary = filePath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new Document(path), Json), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, filePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
