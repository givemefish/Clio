using System.Collections.Concurrent;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>以暫存 DuckDB 檔案儲存工作階段，每個工作階段各有自己的子目錄與資料庫。</summary>
/// <param name="rootDirectory">暫存的上層目錄，應位於目前使用者的本機範圍。不存在時自動建立，只會刪除自己建立的子目錄。</param>
public sealed class DuckDbSessionStore(string rootDirectory) : ISessionStore, ILogQueryService, IAnalysisQueryService, IExportQueryService
{
    private readonly Lock _gate = new();
    private readonly Dictionary<SessionId, StorageSession> _sessions = [];
    private readonly ConcurrentDictionary<string, bool> _uncleaned = new();
    private bool _disposed;

    public IReadOnlyList<string> UncleanedDirectories => [.. _uncleaned.Keys];

    public async Task<ISessionWriter> BeginAsync(IReadOnlyList<LogSource> sources, CancellationToken cancellationToken)
    {
        LogSource[] snapshot = [.. sources];
        if (snapshot.DistinctBy(s => s.Id).Count() != snapshot.Length || snapshot.DistinctBy(s => s.Order).Count() != snapshot.Length)
        {
            throw new ArgumentException("來源的 ID 或順序重複。", nameof(sources));
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        var session = await Task.Run(() => StorageSession.Create(rootDirectory, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        bool disposed;
        lock (_gate)
        {
            disposed = _disposed;
            if (!disposed)
            {
                _sessions.Add(session.Id, session);
            }
        }

        if (disposed)
        {
            await CloseAsync(session).ConfigureAwait(false);
            throw new ObjectDisposedException(nameof(DuckDbSessionStore));
        }

        return new SessionWriter(session, snapshot, () => ReleaseAsync(session.Id));
    }

    public async Task ReleaseAsync(SessionId session)
    {
        StorageSession? found;
        lock (_gate)
        {
            _sessions.TryGetValue(session, out found);
        }

        if (found is not null)
        {
            await CloseAsync(found).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        StorageSession[] sessions;
        lock (_gate)
        {
            _disposed = true;
            sessions = [.. _sessions.Values];
        }

        await Task.WhenAll(sessions.Select(CloseAsync)).ConfigureAwait(false);
        RetryUncleaned();
    }

    public Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken) =>
        GetPageAsync(query, s => s.RequestCount, Sql.SelectRequestPage, DuckDbExtensions.ReadRequestSummary, cancellationToken);

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken) =>
        GetPageAsync(query, s => s.IssueCount, Sql.SelectIssuePage, ReadIssue, cancellationToken);

    public async Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FindCompleted(key.Session) is not { } session)
        {
            return null;
        }

        var rows = await session.RunAsync(
            (connection, token) => connection.Query(
                Sql.SelectRequest, [("source", key.SourceId), ("line", key.LineNumber)], r => ReadDetail(r, key.Session), token),
            cancellationToken).ConfigureAwait(false);
        return rows.SingleOrDefault();
    }

    public Task<AnalysisSummary> GetSummaryAsync(AnalysisCriteria criteria, CancellationToken cancellationToken) =>
        AnalyzeAsync(criteria.Baseline.Background.Session, r => r.GetSummaryAsync(criteria, cancellationToken), cancellationToken);

    public Task<Trend> GetTrendAsync(TrendQuery query, CancellationToken cancellationToken) =>
        AnalyzeAsync(query.Background.Session, r => r.GetTrendAsync(query, cancellationToken), cancellationToken);

    public Task<Page<GroupRow>> GetGroupsAsync(GroupQuery query, CancellationToken cancellationToken) =>
        AnalyzeAsync(query.Criteria.Baseline.Background.Session, r => r.GetGroupsAsync(query, cancellationToken), cancellationToken);

    public Task<Page<RequestSummary>> GetMatchesAsync(MatchQuery query, CancellationToken cancellationToken) =>
        AnalyzeAsync(query.Criteria.Baseline.Background.Session, r => r.GetMatchesAsync(query, cancellationToken), cancellationToken);

    public async Task<ExportPreview> GetPreviewAsync(ExportRequest request, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxRows, ExportPreview.MaxRows);
        cancellationToken.ThrowIfCancellationRequested();
        var projection = new ExportProjection(request, Require(request.Scope.Session).Summary!);
        if (request.Scope is ExportScope.RequestScope requests)
        {
            var page = await AnalyzeAsync(
                request.Scope.Session, r => r.GetExportPageAsync(new(requests.Criteria, 1, maxRows), cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            return new(page.TotalCount, Array.AsReadOnly([.. page.Items.Select(projection.Project)]));
        }

        var issues = await GetIssuesAsync(new(request.Scope.Session, request.Scope.Sources, 1, maxRows), cancellationToken)
            .ConfigureAwait(false);
        return new(issues.TotalCount, Array.AsReadOnly([.. issues.Items.Select(projection.Project)]));
    }

    public IAsyncEnumerable<IReadOnlyList<ExportRow>> ReadAsync(ExportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new ExportReader(Require(request.Scope.Session), request).ReadAsync(ExportReader.BatchSize, cancellationToken);
    }

    /// <summary>供測試直接檢查資料表。</summary>
    internal StorageSession? Find(SessionId id)
    {
        lock (_gate)
        {
            return _sessions.GetValueOrDefault(id);
        }
    }

    private StorageSession? FindCompleted(SessionId id) => Find(id) is { Summary: not null } session ? session : null;

    private StorageSession Require(SessionId id) =>
        FindCompleted(id) ?? throw new InvalidOperationException("工作階段不存在、尚未完成或已釋放。");

    private async Task<T> AnalyzeAsync<T>(SessionId id, Func<AnalysisReader, Task<T>> query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await query(new(Require(id))).ConfigureAwait(false);
    }

    private async Task<Page<T>> GetPageAsync<T>(
        PageQuery query, Func<SourceSummary, long> count, Func<int, string> sql,
        Func<DuckDBDataReader, SessionId, T> map, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(query.PageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.PageSize, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var session = Require(query.Session);

        // 結束寫入時已核對各來源筆數，總數不需再掃描資料表。未知的 ID 在此排除。
        var withRows = session.Summary!.Sources.Where(s => count(s) > 0).ToList();
        var selected = withRows.Where(s => query.Sources.Contains(s.SourceId)).ToList();
        var total = selected.Sum(count);
        var offset = (query.PageNumber - 1L) * query.PageSize;
        if (offset >= total)
        {
            return new([], query.PageNumber, total);
        }

        var filter = selected.Count == withRows.Count ? [] : selected;
        IEnumerable<(string, object)> parameters =
            [("limit", (long)query.PageSize), ("offset", offset), .. filter.Select((s, i) => ($"s{i}", (object)s.SourceId))];
        var items = await session.RunAsync(
            (connection, token) => connection.Query(sql(filter.Count), parameters, r => map(r, query.Session), token),
            cancellationToken).ConfigureAwait(false);
        return new(items, query.PageNumber, total);
    }

    private async Task CloseAsync(StorageSession session)
    {
        await session.CloseAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _sessions.Remove(session.Id);
        }

        if (Directory.Exists(session.Directory))
        {
            _uncleaned.TryAdd(session.Directory, true);
        }

        RetryUncleaned();
    }

    private void RetryUncleaned()
    {
        foreach (var directory in _uncleaned.Keys)
        {
            if (StorageSession.TryDelete(directory))
            {
                _uncleaned.TryRemove(directory, out _);
            }
        }
    }

    private static RequestDetail ReadDetail(DuckDBDataReader reader, SessionId session) => new(
        reader.ReadRequestSummary(session),
        reader.GetNullableInt32(7),
        reader.GetNullableInt64(8),
        reader.GetNullableString(9),
        reader.GetNullableInt64(10),
        reader.GetNullableInt64(11),
        [.. reader.GetFieldValue<List<string>>(12).Zip(
            reader.GetFieldValue<List<string?>>(13), (name, value) => new RawField(name, value))])
    {
        Context = reader.ReadContext(14),
    };

    internal static IssueSummary ReadIssue(DuckDBDataReader reader, SessionId session) => new(
        new(session, reader.GetInt32(0), reader.GetInt64(1)),
        (IssueKind)reader.GetInt32(2),
        reader.GetNullableString(3));
}
