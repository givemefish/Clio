using System.Text.Json;
using Clio.Application;

namespace Clio.Import;

/// <summary>把規則保存在使用者設定資料夾的 JSON 檔。只含使用者選擇儲存的資料夾對應與 IP 對照。</summary>
/// <param name="filePath">規則檔，例如 <c>%LOCALAPPDATA%\Clio\rules.json</c>。首次儲存時才建立。</param>
public sealed class JsonSourceRuleStore(string filePath) : ISourceRuleStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed record Document(FolderRule[]? Folders, ServerIpRule[]? ServerIps);

    public async Task<SourceRules> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SaveAsync(SourceRules rules, CancellationToken cancellationToken) => ChangeAsync(
        current => new(
            [.. current.Folders.Where(r => !Has(rules, r)), .. rules.Folders],
            [.. current.ServerIps.Where(r => !Has(rules, r)), .. rules.ServerIps]),
        cancellationToken);

    public Task RemoveAsync(SourceRules rules, CancellationToken cancellationToken) => ChangeAsync(
        current => new(
            [.. current.Folders.Where(r => !Has(rules, r))],
            [.. current.ServerIps.Where(r => !Has(rules, r))]),
        cancellationToken);

    private static bool Has(SourceRules rules, FolderRule rule) =>
        rules.Folders.Any(r => r.Folder.Equals(rule.Folder, StringComparison.OrdinalIgnoreCase));

    private static bool Has(SourceRules rules, ServerIpRule rule) =>
        rules.ServerIps.Any(r => r.Address.Equals(rule.Address, StringComparison.OrdinalIgnoreCase));

    private async Task ChangeAsync(Func<SourceRules, SourceRules> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SourceRules current;
            try
            {
                current = await ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // 內容損壞時保留一份原檔，避免之後永遠無法儲存。
                File.Copy(filePath, filePath + ".bak", overwrite: true);
                current = SourceRules.Empty;
            }

            var changed = change(current);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);

            // 先寫完暫存檔再取代，中途失敗時原檔不變。
            var temporary = filePath + ".tmp";
            try
            {
                await File.WriteAllTextAsync(
                    temporary, JsonSerializer.Serialize(new Document([.. changed.Folders], [.. changed.ServerIps]), Json), cancellationToken)
                    .ConfigureAwait(false);
                File.Move(temporary, filePath, overwrite: true);
            }
            catch
            {
                TryDelete(temporary);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SourceRules> ReadAsync(CancellationToken cancellationToken)
    {
        string text;
        try
        {
            text = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return SourceRules.Empty;
        }

        var document = JsonSerializer.Deserialize<Document>(text, Json) ?? throw new JsonException();
        // 手動編輯可能缺少必要的值，忽略無法使用的規則。
        return new(
            [.. (document.Folders ?? []).Where(r => !string.IsNullOrWhiteSpace(r?.Folder))],
            [.. (document.ServerIps ?? []).Where(r => !string.IsNullOrWhiteSpace(r?.Address) && !string.IsNullOrWhiteSpace(r.Host))]);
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
