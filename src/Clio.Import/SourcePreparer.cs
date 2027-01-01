using Clio.Application;
using Clio.W3c;

namespace Clio.Import;

/// <summary>列出來源檔案並以有限預覽推估歸屬。只讀取檔案，不寫入任何資料。</summary>
public sealed class SourcePreparer(ISourceRuleStore rules) : ISourcePreparer
{
    /// <summary>每個檔案最多預覽的請求與問題筆數。</summary>
    public const int PreviewRows = 200;

    /// <summary>每個檔案最多預覽的位元組數。</summary>
    public const int PreviewBytes = 256 * 1024;

    /// <summary>同時預覽的檔案數，縮短網路路徑的等待時間。</summary>
    private const int ParallelPreviews = 8;

    private readonly W3cLogParser _parser = new();

    public Task<SourcePreparation> PrepareAsync(SourceRequest request, CancellationToken cancellationToken) =>
        Task.Run(() => RunAsync(request, cancellationToken), cancellationToken);

    private async Task<SourcePreparation> RunAsync(SourceRequest request, CancellationToken cancellationToken)
    {
        var (savedRules, unavailable) = await LoadRulesAsync(cancellationToken).ConfigureAwait(false);
        var files = SourceScanner.Scan(request, cancellationToken);

        var previews = new (LogSource? Source, SkipReason Reason)[files.Found.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, previews.Length),
            new ParallelOptions { MaxDegreeOfParallelism = ParallelPreviews, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var path = files.Found[index].FullPath;
                var source = new LogSource(0, 0, Path.GetFileName(path), path, path, SourceAttribution.Unknown) { DetectHost = request.DetectHosts };
                try
                {
                    var seen = await PreviewAsync(path, savedRules, token).ConfigureAwait(false);
                    previews[index].Source = source with
                    {
                        Attribution = AttributionResolver.Resolve(source, seen, savedRules),
                        ServerIp = seen.ServerIp.Single,
                        SiteCandidates = AttributionResolver.Candidates(source, seen, savedRules),
                    };
                }
                catch (Exception exception) when (FileErrors.IsFileError(exception))
                {
                    previews[index].Reason = FileErrors.Skip(exception);
                }
            }).ConfigureAwait(false);

        var sources = new List<LogSource>();
        var skipped = files.Skipped;
        for (var index = 0; index < previews.Length; index++)
        {
            if (previews[index].Source is { } source)
            {
                sources.Add(source with { Id = sources.Count + 1, Order = sources.Count });
            }
            else
            {
                skipped.Add(new(files.Found[index].Name, previews[index].Reason));
            }
        }

        return new(sources, skipped, files.HasFolders) { Rules = savedRules, RulesUnavailable = unavailable };
    }

    private async Task<(SourceRules Rules, bool Unavailable)> LoadRulesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await rules.LoadAsync(cancellationToken).ConfigureAwait(false), false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return (SourceRules.Empty, true);
        }
    }

    private async Task<SourceObserver> PreviewAsync(string path, SourceRules savedRules, CancellationToken cancellationToken)
    {
        var seen = new SourceObserver(savedRules);
        var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.Asynchronous,
            BufferSize = 0,
        });
        await using (file.ConfigureAwait(false))
        {
            var head = new HeadStream(file, PreviewBytes);
            await using (head.ConfigureAwait(false))
            {
                // 保留一筆不處理。預覽在中途截斷時，最後一筆可能不完整。
                W3cParseResult? pending = null;
                var rows = 0;
                await foreach (var result in _parser.ParseAsync(head, path, cancellationToken).ConfigureAwait(false))
                {
                    Observe(pending);
                    pending = result;
                    if (++rows > PreviewRows)
                    {
                        return seen;
                    }
                }

                if (!head.IsTruncated)
                {
                    Observe(pending);
                }
            }
        }

        return seen;

        void Observe(W3cParseResult? result)
        {
            if (result is W3cLogEntry entry)
            {
                seen.Add(entry);
            }
        }
    }

    /// <summary>只提供檔案開頭的固定長度。</summary>
    private sealed class HeadStream(Stream inner, int limit) : Stream
    {
        private int _remaining = limit;

        /// <summary>已達上限。剛好在上限結束的檔案也視為截斷，只會少看最後一筆。</summary>
        public bool IsTruncated => _remaining == 0;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, _remaining)], cancellationToken).ConfigureAwait(false);
            _remaining -= read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, Math.Min(count, _remaining));
            _remaining -= read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
