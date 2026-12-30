using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Tesserafin.Server.Implementations.Tests.Data;

/// <summary>
/// Seeds rows into a SQLite file migrated to an OLD schema. The current EF model cannot do it: a
/// column a later migration drops (e.g. <c>Users.AuthenticationProviderId</c>, NOT NULL without default) is
/// unknown to the model, so an EF insert at that schema fails.
/// </summary>
internal static class LegacySchemaRows
{
    /// <summary>
    /// Inserts one row: the given values, and a valid non-null value (a date, a GUID, a number) for every other column
    /// that has no default, so a new NOT NULL column cannot silently break the seed.
    /// </summary>
    /// <param name="databasePath">The SQLite file.</param>
    /// <param name="table">The table to insert into.</param>
    /// <param name="values">The columns to set; every other column gets a valid non-null value.</param>
    public static void Insert(string databasePath, string table, IReadOnlyDictionary<string, object> values)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        var columns = new List<(string Name, string Type, bool NotNull, bool HasDefault, bool PrimaryKey)>();
        using (var info = connection.CreateCommand())
        {
#pragma warning disable CA2100 // The table name is a test constant.
            info.CommandText = $"SELECT name, type, \"notnull\", dflt_value IS NOT NULL, pk FROM pragma_table_info('{table}')";
#pragma warning restore CA2100
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                columns.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 1, reader.GetInt64(3) == 1, reader.GetInt64(4) == 1));
            }
        }

        var row = new Dictionary<string, object>(values);
        foreach (var column in columns.Where(c => !row.ContainsKey(c.Name)))
        {
            if (column.PrimaryKey && column.Type.Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            row[column.Name] = column.Type.ToUpperInvariant() switch
            {
                "INTEGER" => 1,
                "REAL" => 1.5,
                "BLOB" => new byte[] { 1 },
                _ when column.Name.Contains("Date", StringComparison.Ordinal) => "2026-01-02 03:04:05",
                _ => Guid.NewGuid().ToString(),
            };
        }

        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Table and column names come from the test and the schema; every value is a parameter.
        command.CommandText = $"INSERT INTO \"{table}\" ({string.Join(", ", row.Keys.Select(k => $"\"{k}\""))}) "
            + $"VALUES ({string.Join(", ", row.Keys.Select((_, i) => $"$p{i}"))})";
#pragma warning restore CA2100
        var index = 0;
        foreach (var value in row.Values)
        {
            command.Parameters.AddWithValue($"$p{index++}", value);
        }

        command.ExecuteNonQuery();
    }
}
