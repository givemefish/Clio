using System.Collections.Concurrent;
using System.Net;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

/// <summary>以暫存 DuckDB 檔案儲存工作階段，每個工作階段各有自己的子目錄與資料庫。</summary>
/// <param name="rootDirectory">暫存的上層目錄，應位於目前使用者的本機範圍。不存在時自動建立，只會刪除自己建立的子目錄。</param>
public sealed class DuckDbSessionStore(string rootDirectory) : ISessionStore, ILogQueryService, IAnalysisQueryService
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
        Context = new(ReadOrigin(reader))
        {
            Device = (DerivedState)reader.GetInt32(18) switch
            {
                DerivedState.NotDerived => DeviceInfo.NotDerived,
                DerivedState.Missing => DeviceInfo.Missing,
                DerivedState.Unknown => DeviceInfo.Unknown,
                _ => DeviceInfo.Known(reader.GetNullableString(19), reader.GetNullableString(20), (DeviceKind?)reader.GetNullableInt32(21)),
            },
            Referer = (DerivedState)reader.GetInt32(22) switch
            {
                DerivedState.NotDerived => RefererInfo.NotDerived,
                DerivedState.Missing => RefererInfo.Missing,
                DerivedState.Unknown => RefererInfo.Unknown,
                _ => RefererInfo.Known(reader.GetString(23)),
            },
        },
    };

    private static ClientOrigin ReadOrigin(DuckDBDataReader reader)
    {
        var peer = reader.IsDBNull(14) ? null : IPAddress.Parse(reader.GetString(14));
        return (OriginEvidence)reader.GetInt32(16) switch
        {
            OriginEvidence.DirectPeer => ClientOrigin.Direct(peer!),
            OriginEvidence.ForwardedChain => ClientOrigin.Forwarded(peer!, IPAddress.Parse(reader.GetString(15))),
            _ => ClientOrigin.Unknown(peer, (OriginUnknownReason)reader.GetInt32(17)),
        };
    }

    private static IssueSummary ReadIssue(DuckDBDataReader reader, SessionId session) => new(
        new(session, reader.GetInt32(0), reader.GetInt64(1)),
        (IssueKind)reader.GetInt32(2),
        reader.GetNullableString(3));
}
