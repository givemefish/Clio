using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

internal sealed class SessionWriter(StorageSession session, IReadOnlyList<LogSource> sources, Func<Task> abandon) : ISessionWriter
{
    private enum State
    {
        Ready,
        Busy,
        Completed,
        Failed,
    }

    private readonly Dictionary<int, LogSource> _sources = sources.ToDictionary(s => s.Id);
    private readonly Dictionary<int, (long Requests, long Issues)> _written = sources.ToDictionary(s => s.Id, _ => (0L, 0L));
    private State _state = State.Ready;

    public SessionId Id => session.Id;

    public Task WriteAsync(
        IReadOnlyList<RequestDetail> requests, IReadOnlyList<IssueSummary> issues, CancellationToken cancellationToken) =>
        ExclusiveAsync(State.Ready, (connection, token) =>
        {
            foreach (var key in requests.Select(r => r.Summary.Key).Concat(issues.Select(i => i.Key)))
            {
                if (key.Session != Id || key.LineNumber < 1 || !_sources.ContainsKey(key.SourceId))
                {
                    throw new ArgumentException("資料列的工作階段、來源或行號無效。");
                }
            }

            using var transaction = connection.BeginTransaction();
            if (requests.Count > 0)
            {
                using var appender = connection.CreateAppender("requests");
                foreach (var request in requests)
                {
                    token.ThrowIfCancellationRequested();
                    Append(appender, request);
                }

                appender.Close();
            }

            if (issues.Count > 0)
            {
                using var appender = connection.CreateAppender("issues");
                foreach (var issue in issues)
                {
                    token.ThrowIfCancellationRequested();
                    Append(appender, issue);
                }

                appender.Close();
            }

            token.ThrowIfCancellationRequested();
            transaction.Commit();

            foreach (var request in requests)
            {
                var id = request.Summary.Key.SourceId;
                _written[id] = _written[id] with { Requests = _written[id].Requests + 1 };
            }

            foreach (var issue in issues)
            {
                var id = issue.Key.SourceId;
                _written[id] = _written[id] with { Issues = _written[id].Issues + 1 };
            }

            return true;
        }, cancellationToken);

    public Task<SessionSummary> CompleteAsync(
        IReadOnlyDictionary<int, SourceAttribution> finalAttributions, CancellationToken cancellationToken) =>
        ExclusiveAsync(State.Completed, (connection, token) =>
        {
            if (finalAttributions.Keys.Any(id => !_sources.ContainsKey(id)))
            {
                throw new ArgumentException("歸屬中的來源不存在。", nameof(finalAttributions));
            }

            var stored = connection
                .Query(Sql.CountBySource, [], r => (Id: r.GetInt32(0), Requests: r.GetInt64(1), Issues: r.GetInt64(2)), token)
                .ToDictionary(r => r.Id, r => (r.Requests, r.Issues));
            if (_written.Any(w => stored.GetValueOrDefault(w.Key) != w.Value))
            {
                throw new StorageException(ImportFailureReason.StorageFailure, "暫存筆數與寫入筆數不符。");
            }

            if (connection.Query(Sql.FindDuplicateKey, [], _ => true, token).Count > 0)
            {
                throw new StorageException(ImportFailureReason.StorageFailure, "同一來源的行號重複。");
            }

            using (var transaction = connection.BeginTransaction())
            {
                using (var appender = connection.CreateAppender("sources"))
                {
                    foreach (var source in _sources.Values)
                    {
                        Append(appender, source, finalAttributions.GetValueOrDefault(source.Id, source.Attribution), _written[source.Id]);
                    }

                    appender.Close();
                }

                transaction.Commit();
            }

            var summary = new SessionSummary(Id, connection.Query(Sql.SelectSources, [], ReadSource, token));
            session.Summary = summary;
            return summary;
        }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_state != State.Completed)
        {
            await abandon().ConfigureAwait(false);
        }
    }

    private async Task<T> ExclusiveAsync<T>(
        State next, Func<DuckDBConnection, CancellationToken, T> operation, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _state, State.Busy, State.Ready) != State.Ready)
        {
            throw new InvalidOperationException("寫入者正在使用、已結束或已失敗。");
        }

        var result = State.Failed;
        try
        {
            var value = await session.RunAsync(operation, cancellationToken).ConfigureAwait(false);
            result = next;
            return value;
        }
        finally
        {
            _state = result;
        }
    }

    private void Append(DuckDBAppender appender, RequestDetail request)
    {
        var summary = request.Summary;
        var context = request.Context;
        appender.CreateRow()
            .AppendValue(summary.Key.SourceId)
            .AppendValue(_sources[summary.Key.SourceId].Order)
            .AppendValue(summary.Key.LineNumber)
            .AppendValue(summary.TimeUtc?.UtcTicks)
            .AppendValue(summary.Method)
            .AppendValue(summary.UriStem)
            .AppendValue(summary.Status)
            .AppendValue(request.SubStatus)
            .AppendValue(request.Win32Status)
            .AppendValue(request.BytesSent)
            .AppendValue(request.BytesReceived)
            .AppendValue(summary.TimeTakenMilliseconds)
            .AppendValue(request.ClientIp)
            .AppendValue(request.Fields.Select(f => f.Name).ToList())
            .AppendValue(request.Fields.Select(f => f.Value).ToList())
            .AppendValue(context.Origin.Peer)
            .AppendValue(context.Origin.Source)
            .AppendValue((int)context.Origin.Evidence)
            .AppendValue((int?)context.Origin.UnknownReason)
            .AppendValue((int)context.Device.State)
            .AppendValue(context.Device.Browser)
            .AppendValue(context.Device.OperatingSystem)
            .AppendValue((int?)context.Device.Kind)
            .AppendValue((int)context.Referer.State)
            .AppendValue(context.Referer.Site)
            .EndRow();
    }

    private void Append(DuckDBAppender appender, IssueSummary issue) =>
        appender.CreateRow()
            .AppendValue(issue.Key.SourceId)
            .AppendValue(_sources[issue.Key.SourceId].Order)
            .AppendValue(issue.Key.LineNumber)
            .AppendValue((int)issue.Kind)
            .AppendValue(issue.FieldName)
            .EndRow();

    private static void Append(
        DuckDBAppender appender, LogSource source, SourceAttribution attribution, (long Requests, long Issues) counts) =>
        appender.CreateRow()
            .AppendValue(source.Id)
            .AppendValue(source.Order)
            .AppendValue(source.DisplayName)
            .AppendValue(attribution.Environment)
            .AppendValue(attribution.Host)
            .AppendValue(attribution.Site)
            .AppendValue((int)attribution.Evidence)
            .AppendValue(attribution.HasConflict)
            .AppendValue(attribution.HasSiteConflict)
            .AppendValue(attribution.IsSiteFromRule)
            .AppendValue(counts.Requests)
            .AppendValue(counts.Issues)
            .EndRow();

    private static SourceSummary ReadSource(DuckDBDataReader reader) => new(
        reader.GetInt32(0),
        reader.GetString(1),
        new(reader.GetNullableString(2), reader.GetNullableString(3), reader.GetNullableString(4),
            (HostEvidence)reader.GetInt32(5), reader.GetBoolean(6), reader.GetBoolean(7), reader.GetBoolean(8)),
        reader.GetInt64(9),
        reader.GetInt64(10));
}
