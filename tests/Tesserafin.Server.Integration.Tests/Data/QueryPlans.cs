using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tesserafin.Server.Integration.Tests.Data;

/// <summary>
/// Reads how SQLite runs each statement. One that reads a whole table is fast in a test and slow in a large
/// library; one that reads it again for each row of another table takes minutes.
/// </summary>
/// <remarks>
/// The databases of the tests have the statistics of every server, so these are the plans of a large library.
/// </remarks>
public sealed partial class QueryPlans : DbCommandInterceptor
{
    // An index search on these columns alone finds everything that a user or a library has.
    private static readonly HashSet<string> _broadColumns = ["UserId", "Type", "TopParentId", "IsFolder", "IsVirtualItem", "MediaType", "ExtraType", "Played", "IsFavorite"];

    private readonly ConcurrentDictionary<string, (string Read, bool IsRepeated)[]> _statements = new();

    /// <summary>
    /// Gets the number of different statements that were checked.
    /// </summary>
    public int Checked => _statements.Count;

    /// <summary>
    /// Gets how each table is read, each with its statement.
    /// </summary>
    public IEnumerable<string> Reads => Find(_ => true);

    /// <summary>
    /// Gets the reads of a whole table, each with its statement.
    /// </summary>
    public IEnumerable<string> Scans => Find(read => IsScan(read.Read));

    /// <summary>
    /// Gets the reads of a whole table, or of everything a user or a library has, that are repeated for each
    /// row, each with its statement.
    /// </summary>
    public IEnumerable<string> RepeatedReads => Find(read => read.IsRepeated && (IsScan(read.Read) || IsBroadSearch(read.Read)));

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Check(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Check(command);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Check(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(command);
        return new(result);
    }

    private IEnumerable<string> Find(Func<(string Read, bool IsRepeated), bool> filter)
        => _statements.SelectMany(statement => statement.Value.Where(filter), (statement, read) => $"{read.Read}: {statement.Key}");

    private void Check(DbCommand command)
    {
        // Only the first statement of a batch would be explained, and the others would run.
        if (command.CommandText.TrimEnd().TrimEnd(';').Contains(';', StringComparison.Ordinal) || !Statement().IsMatch(command.CommandText))
        {
            return;
        }

        _statements.GetOrAdd(command.CommandText, _ => ReadsOf(command));
    }

    private static (string Read, bool IsRepeated)[] ReadsOf(DbCommand command)
    {
        using var explain = command.Connection!.CreateCommand();
        explain.Transaction = command.Transaction;
#pragma warning disable CA2100 // The statement is the one Entity Framework is about to run.
        explain.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
#pragma warning restore CA2100
        foreach (DbParameter parameter in command.Parameters)
        {
            explain.Parameters.Add(new SqliteParameter(parameter.ParameterName, parameter.Value));
        }

        var steps = new List<(int Id, int Parent, string Detail)>();
        using (var reader = explain.ExecuteReader())
        {
            while (reader.Read())
            {
                steps.Add((reader.GetInt32(0), reader.GetInt32(1), reader.GetString(3)));
            }
        }

        var tables = Alias().Matches(command.CommandText).Select(match => match.Groups[1].Value).ToHashSet();
        return steps
            .Where(step => Loop().IsMatch(step.Detail) && tables.Contains(step.Detail.Split(' ')[1]))
            .Select(step => (step.Detail, IsInnerLoop(steps, step) || IsRunForEachRow(steps, step.Parent)))
            .ToArray();
    }

    private static bool IsScan(string detail) => detail.StartsWith("SCAN ", StringComparison.Ordinal);

    private static bool IsBroadSearch(string detail)
    {
        var columns = SearchedColumn().Matches(detail).Select(match => match.Groups[1].Value).ToArray();
        return columns.Length > 0 && columns.All(_broadColumns.Contains)
            && (!columns.Contains("UserId") || detail.Contains(" IX_UserData_", StringComparison.Ordinal)); // a user has few rows in the other tables
    }

    // The loops of a join are listed from the outer one to the inner ones, below the same parent.
    private static bool IsInnerLoop(List<(int Id, int Parent, string Detail)> steps, (int Id, int Parent, string Detail) step)
        => steps.TakeWhile(other => other != step).Any(other => other.Parent == step.Parent && Loop().IsMatch(other.Detail));

    private static bool IsRunForEachRow(List<(int Id, int Parent, string Detail)> steps, int id)
    {
        while (id != 0)
        {
            var step = steps.Single(other => other.Id == id);
            if (step.Detail.StartsWith("CORRELATED ", StringComparison.Ordinal))
            {
                return true;
            }

            // It does not depend on the row, so SQLite runs it once and keeps the result.
            if (step.Detail.Contains("SUBQUERY", StringComparison.Ordinal) || step.Detail.StartsWith("MATERIALIZE ", StringComparison.Ordinal))
            {
                return false;
            }

            id = step.Parent;
        }

        return false;
    }

    [GeneratedRegex(@"^\s*(SELECT|WITH|UPDATE|DELETE)\b")]
    private static partial Regex Statement();

    [GeneratedRegex("(?:FROM|JOIN) \"\\w+\" AS \"(\\w+)\"")]
    private static partial Regex Alias();

    [GeneratedRegex("^(SCAN|SEARCH) ")]
    private static partial Regex Loop();

    [GeneratedRegex(@"(\w+)\)?(?:=|>|<)\?")]
    private static partial Regex SearchedColumn();
}
