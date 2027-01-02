using Clio.Application;
using Clio.Storage.Tests;

namespace Clio.Export.Tests;

/// <summary>每個測試各有自己的工作階段與輸出資料夾。</summary>
public abstract class ExportFixture : StoreFixture
{
    protected const string Original = "原有內容";

    protected string Output { get; } = Directory.CreateTempSubdirectory("clio 匯出's ").FullName;

    protected string Target => Path.Combine(Output, "out.dat");

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(Output, recursive: true);
    }

    protected static ExportRequest Request(ExportScope scope, ExportFormat format, params ExportField[] fields)
    {
        Assert.True(ExportRequest.TryCreate(
            scope, fields.Length > 0 ? fields : scope.AvailableColumns.Select(c => c.Field), format, out var request, out _));
        return request;
    }

    protected ExportDestination To(string path, bool canOverwrite = false, params string[] locked)
    {
        Assert.True(ExportDestination.TryCreate(path, canOverwrite, [Root, .. locked], out var destination, out _));
        return destination;
    }

    private protected Task<ExportOutcome> ExportAsync(
        ExportRequest request, ExportDestination? destination = null, Action<ExportProgress>? progress = null,
        ExportFiles? files = null, CancellationToken cancellationToken = default) =>
        new ExportService(Store, files ?? new()).ExportAsync(
            request, destination ?? To(Target), new ActionProgress(progress ?? (_ => { })), cancellationToken);

    /// <summary>原檔沒有改變，也沒有遺留暫存檔。</summary>
    protected void AssertUntouched()
    {
        Assert.Equal(Original, File.ReadAllText(Target));
        Assert.Equal([Target], Directory.GetFiles(Output));
    }

    protected static RequestDetail Row(long line, string? uri, DateTimeOffset? time = null, long? sent = null) =>
        new(new(new(default, 1, line), time, null, uri, null, null), null, null, null, sent, null, []);

    private protected Task<SessionSummary> ImportAsync(IEnumerable<RequestDetail> rows, params IssueSummary[] issues) =>
        ImportAsync([SampleData.File(1, "a,b.log", SourceAttribution.Unknown, [.. rows], issues)]);

    protected sealed class ActionProgress(Action<ExportProgress> handler) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => handler(value);
    }

    /// <summary>寫到指定容量後回報磁碟已滿，也可模擬無法刪除。</summary>
    private protected sealed class FaultyFiles : ExportFiles
    {
        public int Capacity { get; init; }

        public bool CanDelete { get; init; } = true;

        public override Stream Create(string path) => new LimitedStream(path, Capacity);

        public override void Delete(string path)
        {
            if (!CanDelete)
            {
                throw new IOException(path);
            }

            base.Delete(path);
        }

        private sealed class LimitedStream(string path, int capacity) : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0)
        {
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
                Length + buffer.Length > capacity
                    ? throw new IOException($"{Name} 磁碟已滿", unchecked((int)0x80070070))
                    : base.WriteAsync(buffer, cancellationToken);
        }
    }
}
