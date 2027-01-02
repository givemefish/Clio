using System.Net;
using Clio.Application;
using DuckDB.NET.Data;

namespace Clio.Storage;

internal static class DuckDbExtensions
{
    public static void Execute(this DuckDBConnection connection, string sql, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        cancellationToken.ThrowIfCancellationRequested();
        using var registration = cancellationToken.Register(command.Cancel);
        command.ExecuteNonQuery();
    }

    /// <summary>執行查詢並轉換每一列。結果集須由 SQL 限制大小。</summary>
    public static List<T> Query<T>(
        this DuckDBConnection connection, string sql, IEnumerable<(string Name, object Value)> parameters,
        Func<DuckDBDataReader, T> map, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.Add(new DuckDBParameter(name, value));
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var registration = cancellationToken.Register(command.Cancel);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(map(reader));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return rows;
    }

    /// <summary>讀取前七欄，順序與 <see cref="Sql.RequestPage"/> 相同。</summary>
    public static RequestSummary ReadRequestSummary(this DuckDBDataReader reader, SessionId session) => new(
        new(session, reader.GetInt32(0), reader.GetInt64(1)),
        reader.IsDBNull(2) ? null : new DateTimeOffset(reader.GetInt64(2), TimeSpan.Zero),
        reader.GetNullableString(3),
        reader.GetNullableString(4),
        reader.GetNullableInt32(5),
        reader.GetNullableInt64(6));

    /// <summary>欄位順序與 <see cref="Sql.ExportPage"/> 相同。</summary>
    public static RequestDetail ReadExportDetail(this DuckDBDataReader reader, SessionId session) => new(
        reader.ReadRequestSummary(session), reader.GetNullableInt32(7), reader.GetNullableInt64(8), null,
        reader.GetNullableInt64(9), reader.GetNullableInt64(10), [])
    {
        Context = reader.ReadContext(11),
    };

    /// <summary>從 <paramref name="start"/> 起讀取十欄，順序為 peer_ip 至 referer_site。</summary>
    public static RequestContext ReadContext(this DuckDBDataReader reader, int start)
    {
        var peer = reader.IsDBNull(start) ? null : IPAddress.Parse(reader.GetString(start));
        return new((OriginEvidence)reader.GetInt32(start + 2) switch
        {
            OriginEvidence.DirectPeer => ClientOrigin.Direct(peer!),
            OriginEvidence.ForwardedChain => ClientOrigin.Forwarded(peer!, IPAddress.Parse(reader.GetString(start + 1))),
            _ => ClientOrigin.Unknown(peer, (OriginUnknownReason)reader.GetInt32(start + 3)),
        })
        {
            Device = (DerivedState)reader.GetInt32(start + 4) switch
            {
                DerivedState.NotDerived => DeviceInfo.NotDerived,
                DerivedState.Missing => DeviceInfo.Missing,
                DerivedState.Unknown => DeviceInfo.Unknown,
                _ => DeviceInfo.Known(
                    reader.GetNullableString(start + 5), reader.GetNullableString(start + 6), (DeviceKind?)reader.GetNullableInt32(start + 7)),
            },
            Referer = (DerivedState)reader.GetInt32(start + 8) switch
            {
                DerivedState.NotDerived => RefererInfo.NotDerived,
                DerivedState.Missing => RefererInfo.Missing,
                DerivedState.Unknown => RefererInfo.Unknown,
                _ => RefererInfo.Known(reader.GetString(start + 9)),
            },
        };
    }

    public static string? GetNullableString(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static int? GetNullableInt32(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    public static long? GetNullableInt64(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
}
