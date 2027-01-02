using Clio.Application;

namespace Clio.Storage.Tests;

public sealed class LifecycleTests : StoreFixture
{
    [Fact]
    public async Task B4_failed_second_batch_keeps_the_previous_session()
    {
        var old = await ImportAsync(SampleData.AB());
        var files = SampleData.M();
        var writer = await Store.BeginAsync([.. files.Select(f => f.Source)], default);
        await writer.WriteAsync(Own(writer, files[0].Requests), [], default);

        // 移除問題表，讓 DuckDB 在第二批寫完請求之後真的失敗。
        Raw(writer.Id, "DROP TABLE issues");
        var exception = await Assert.ThrowsAsync<StorageException>(
            () => writer.WriteAsync(Own(writer, files[3].Requests), Own(writer, files[3].Issues), default));

        Assert.Equal(ImportFailureReason.StorageFailure, exception.Reason);
        Assert.DoesNotContain("issues", exception.Message);
        Assert.Equal(["4"], Raw(writer.Id, "SELECT count(*) FROM requests"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WriteAsync([], [], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.CompleteAsync(NoChanges, default));
        await AssertCountsAsync(old, SourceScope.All, 4, 3);

        var directory = Store.Find(writer.Id)!.Directory;
        await writer.DisposeAsync();

        Assert.False(Directory.Exists(directory));
        await AssertCountsAsync(old, SourceScope.All, 4, 3);
        await AssertCountsAsync(await ImportAsync(files), SourceScope.All, 18, 4);
    }

    [Fact]
    public async Task Canceled_write_is_rolled_back_and_cleaned_up()
    {
        var old = await ImportAsync(SampleData.AB());
        var file = SampleData.Paging()[0];
        var writer = await Store.BeginAsync([file.Source], default);
        await writer.WriteAsync(Own(writer, file.Requests.Take(200)), [], default);
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.WriteAsync(
            new CancelWhileReading<RequestDetail>(Own(writer, file.Requests.Skip(200)), cancellation), [], cancellation.Token));

        Assert.Equal(["200"], Raw(writer.Id, "SELECT count(*) FROM requests"));
        await writer.DisposeAsync();
        Assert.Single(Directory.GetDirectories(Root));
        await AssertCountsAsync(old, SourceScope.All, 4, 3);
    }

    [Fact]
    public async Task Canceled_completion_never_becomes_readable()
    {
        await using var writer = await Store.BeginAsync([], default);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.CompleteAsync(NoChanges, new(canceled: true)));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Store.GetRequestsAsync(new(writer.Id, SourceScope.All, 1, 200), default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Same_line_cannot_be_stored_twice(bool asIssue)
    {
        var file = SampleData.AB()[0];
        await using var writer = await Store.BeginAsync([file.Source], default);
        await writer.WriteAsync(Own(writer, file.Requests), [], default);
        await writer.WriteAsync(
            asIssue ? [] : Own(writer, file.Requests.Take(1)),
            asIssue ? Own(writer, [SampleData.Issue(1, 3, IssueKind.InvalidNumber)]) : [], default);

        await Assert.ThrowsAsync<StorageException>(() => writer.CompleteAsync(NoChanges, default));
    }

    [Fact]
    public async Task Missing_rows_are_found_before_completion()
    {
        var file = SampleData.AB()[0];
        await using var writer = await Store.BeginAsync([file.Source], default);
        await writer.WriteAsync(Own(writer, file.Requests), [], default);
        Raw(writer.Id, "DELETE FROM requests WHERE line_number = 5");

        await Assert.ThrowsAsync<StorageException>(() => writer.CompleteAsync(NoChanges, default));
    }

    [Fact]
    public async Task Invalid_keys_are_rejected()
    {
        var file = SampleData.AB()[0];
        foreach (var change in (Func<EntryKey, EntryKey>[])
            [k => k with { SourceId = 9 }, k => k with { LineNumber = 0 }, k => k with { Session = default }])
        {
            await using var writer = await Store.BeginAsync([file.Source], default);
            var row = Own(writer, file.Requests)[0];
            await Assert.ThrowsAsync<ArgumentException>(
                () => writer.WriteAsync([row with { Summary = row.Summary with { Key = change(row.Summary.Key) } }], [], default));
        }

        await using var other = await Store.BeginAsync([file.Source], default);
        await Assert.ThrowsAsync<ArgumentException>(() => other.CompleteAsync(
            new Dictionary<int, SourceAttribution> { [9] = SourceAttribution.Unknown }, default));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.BeginAsync([file.Source, file.Source with { Order = 5 }], default));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.BeginAsync([file.Source, file.Source with { Id = 5 }], default));
    }

    [Fact]
    public async Task Release_waits_for_running_queries_and_deletes_only_its_own_directory()
    {
        Directory.CreateDirectory(Root);
        var foreign = Path.Combine(Root, "other.txt");
        await File.WriteAllTextAsync(foreign, "x");
        var first = await ImportAsync(SampleData.Paging());
        var second = await ImportAsync(SampleData.AB());
        var key = new EntryKey(first.Id, 1, 2);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        var running = Store.Find(first.Id)!.RunAsync((_, token) =>
        {
            entered.Set();
            proceed.Wait(CancellationToken.None);
            return token.IsCancellationRequested;
        }, default);
        entered.Wait();

        var release = Store.ReleaseAsync(first.Id);
        var again = Store.ReleaseAsync(first.Id);
        await Task.Delay(100);
        Assert.False(release.IsCompleted);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.GetRequestDetailAsync(key, default));
        Assert.True(ExportRequest.TryCreate(
            ExportScope.Requests(first.Id, SourceScope.All), [ExportField.LineNumber], ExportFormat.Csv, out var export, out _));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.GetPreviewAsync(export, 1, default));
        proceed.Set();

        Assert.True(await running);
        await Task.WhenAll(release, again);
        Assert.Null(await Store.GetRequestDetailAsync(key, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestsAsync(first, SourceScope.All));
        await AssertCountsAsync(second, SourceScope.All, 4, 3);
        Assert.Single(Directory.GetDirectories(Root));
        Assert.True(File.Exists(foreign));
        File.Delete(foreign);
    }

    [Fact]
    public async Task Canceled_query_stops_a_running_statement()
    {
        var session = await ImportAsync(SampleData.AB());
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        // 未取消時需執行數分鐘。
        var query = Store.Find(session.Id)!.RunAsync(
            (connection, token) => connection.Query(
                "SELECT sum(a.range * b.range % 7) FROM range(10000000) a, range(1000000) b", [], _ => 0, token), cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.WaitAsync(TimeSpan.FromSeconds(30)));
        await AssertCountsAsync(session, SourceScope.All, 4, 3);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Store.GetRequestsAsync(new(session.Id, SourceScope.All, 1, 200), new(canceled: true)));
    }

    [Fact]
    public async Task Disposing_the_store_abandons_unfinished_sessions()
    {
        await ImportAsync(SampleData.AB());
        var writer = await Store.BeginAsync([], default);

        await Store.DisposeAsync();

        Assert.Empty(Directory.GetDirectories(Root));
        await writer.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Store.BeginAsync([], default));
    }

    [Fact]
    public async Task Unusable_root_is_reported_without_its_path()
    {
        await File.WriteAllTextAsync(Root, "");
        try
        {
            var exception = await Assert.ThrowsAsync<StorageException>(() => Store.BeginAsync([], default));
            Assert.DoesNotContain(Root, exception.Message);
        }
        finally
        {
            File.Delete(Root);
        }
    }

    [WindowsFact]
    public async Task Locked_directory_is_reported_and_retried()
    {
        var session = await ImportAsync(SampleData.AB());
        var directory = Store.Find(session.Id)!.Directory;
        await using (new FileStream(Path.Combine(directory, "locked"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await Store.ReleaseAsync(session.Id);
            Assert.Equal([directory], Store.UncleanedDirectories);
        }

        await Store.DisposeAsync();
        Assert.Empty(Store.UncleanedDirectories);
    }

    /// <summary>逐筆讀到第 100 筆時取消。</summary>
    private sealed class CancelWhileReading<T>(T[] items, CancellationTokenSource cancellation) : IReadOnlyList<T>
    {
        private int _passes;

        public int Count => items.Length;

        public T this[int index] => items[index];

        public IEnumerator<T> GetEnumerator()
        {
            // 第一輪是寫入前的檢查。
            var writing = ++_passes == 2;
            for (var index = 0; index < items.Length; index++)
            {
                if (writing && index == 100)
                {
                    cancellation.Cancel();
                }

                yield return items[index];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
