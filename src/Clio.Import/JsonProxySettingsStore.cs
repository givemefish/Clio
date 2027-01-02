using System.Text.Json;
using Clio.Application;

namespace Clio.Import;

/// <summary>把可信代理設定保存在使用者設定資料夾的 JSON 檔。</summary>
/// <param name="filePath">設定檔，例如 <c>%LOCALAPPDATA%\Clio\proxy.json</c>。首次儲存時才建立。</param>
public sealed class JsonProxySettingsStore(string filePath) : IProxySettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed record Document(string?[]? TrustedNetworks, string?[]? ForwardedFields);

    public async Task<ProxySettings> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var text = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            var document = JsonSerializer.Deserialize<Document>(text, Json);

            // 只套用有效的部分會改變判讀結果，因此任何一項無效就整份不採用。
            return document is { TrustedNetworks: { } networks, ForwardedFields: { } fields }
                && ProxySettings.TryCreate(networks, fields).Settings is { } settings
                    ? settings
                    : throw new InvalidDataException("可信代理設定的內容無效。");
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return ProxySettings.Empty;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(ProxySettings settings, CancellationToken cancellationToken)
    {
        var document = new Document([.. settings.TrustedNetworks.Select(n => n.ToString())], [.. settings.ForwardedFields]);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporary = filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);

            // 先寫完暫存檔再取代，中途失敗時原檔不變。
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(document, Json), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, filePath, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (FileErrors.IsFileError(exception))
        {
            // 下次儲存會覆寫。
        }
    }
}
