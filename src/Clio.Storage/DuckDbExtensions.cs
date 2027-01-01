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

    public static string? GetNullableString(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static int? GetNullableInt32(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    public static long? GetNullableInt64(this DuckDBDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
}
