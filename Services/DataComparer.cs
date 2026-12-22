using System.Text.Json;
using Microsoft.Data.SqlClient;
using Panda.Models;

namespace Panda.Services;

/// <summary>Compares the rows of one table, matched by primary key.</summary>
public class DataComparer(IConfiguration configuration)
{
    private readonly long _rowLimit = configuration.GetValue("Panda:DataRowLimit", 200_000L);

    public async Task<ComparisonItem> CompareAsync(
        string alphaString, string betaString, TableInfo? alpha, TableInfo? beta,
        Action<long> progress, CancellationToken cancel)
    {
        var named = alpha ?? beta!;
        var item = new ComparisonItem
        {
            Kind = ItemKind.Data,
            SchemaName = named.SchemaName,
            ObjectName = named.TableName
        };

        // A connection that cannot be opened ends the run; a failed query only marks this table.
        await using var alphaConnection = alpha is null ? null : await OpenAsync(alphaString, cancel);
        await using var betaConnection = beta is null ? null : await OpenAsync(betaString, cancel);

        try
        {
            var alphaCount = alpha is null ? 0 : await CountAsync(alphaConnection!, alpha, cancel);
            var betaCount = beta is null ? 0 : await CountAsync(betaConnection!, beta, cancel);

            if (alpha is null || beta is null)
            {
                item.Status = alpha is null ? ItemStatus.BetaOnly : ItemStatus.AlphaOnly;
                item.AlphaOnlyRows = alphaCount;
                item.BetaOnlyRows = betaCount;
            }
            else if (Math.Max(alphaCount, betaCount) > _rowLimit)
            {
                Skip(item, $"More than {_rowLimit:N0} rows.");
            }
            else
            {
                await CompareRowsAsync(item, alphaConnection!, betaConnection!, alpha, beta, progress, cancel);
            }
        }
        catch (Exception error) when (!cancel.IsCancellationRequested
            && alphaConnection?.State is not System.Data.ConnectionState.Closed
            && betaConnection?.State is not System.Data.ConnectionState.Closed)
        {
            item.Rows.Clear();
            item.IdenticalRows = item.DifferentRows = item.AlphaOnlyRows = item.BetaOnlyRows = null;
            Skip(item, error.Message);
        }

        return item;
    }

    private static void Skip(ComparisonItem item, string reason)
    {
        item.Status = ItemStatus.NotCompared;
        item.Note = reason;
    }

    private static async Task<SqlConnection> OpenAsync(string connectionString, CancellationToken cancel)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancel);
        return connection;
    }

    private static string From(TableInfo table) =>
        $"FROM {SqlLiteral.Name(table.SchemaName)}.{SqlLiteral.Name(table.TableName)}";

    private static async Task<long> CountAsync(SqlConnection connection, TableInfo table, CancellationToken cancel)
    {
        await using var command = new SqlCommand($"SELECT COUNT_BIG(*) {From(table)}", connection) { CommandTimeout = 0 };
        return (long)(await command.ExecuteScalarAsync(cancel))!;
    }

    public static bool Skipped(ColumnInfo c) =>
        c.IsComputed || c.IsGenerated || c.TypeName is "timestamp" or "sql_variant";

    private static async Task CompareRowsAsync(
        ComparisonItem item, SqlConnection alphaConnection, SqlConnection betaConnection,
        TableInfo alpha, TableInfo beta, Action<long> progress, CancellationToken cancel)
    {
        var alphaKey = alpha.Key.Select(c => c.Name).ToList();
        var betaKey = beta.Key.Select(c => c.Name).ToList();

        if (alphaKey.Count == 0 || betaKey.Count == 0)
        {
            Skip(item, "No primary key.");
            return;
        }
        if (!alphaKey.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(betaKey))
        {
            Skip(item, $"Primary keys differ. Alpha: {string.Join(", ", alphaKey)}. Beta: {string.Join(", ", betaKey)}.");
            return;
        }

        var betaByName = beta.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var columns = new List<(ColumnInfo Alpha, ColumnInfo Beta)>();
        var notes = new List<string>();

        foreach (var column in alpha.Columns)
        {
            if (!betaByName.Remove(column.Name, out var other)) notes.Add($"{column.Name} is only in Alpha.");
            else if (Skipped(column) || Skipped(other)) notes.Add($"{column.Name} is not compared.");
            else
            {
                columns.Add((column, other));
                if ((column.TypeName, column.MaxLength, column.Precision, column.Scale) !=
                    (other.TypeName, other.MaxLength, other.Precision, other.Scale))
                    notes.Add($"{column.Name} has a different type on each side.");
            }
        }
        notes.AddRange(betaByName.Keys.Select(name => $"{name} is only in Beta."));

        // Where each key column sits in the compared columns, and whether case counts for it.
        var key = alphaKey.Select(name =>
        {
            var index = columns.FindIndex(c => c.Alpha.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var ignoreCase = index >= 0
                && IgnoresCase(columns[index].Alpha) && IgnoresCase(columns[index].Beta);
            return (Index: index, IgnoreCase: ignoreCase);
        }).ToList();

        if (key.Any(k => k.Index < 0))
        {
            Skip(item, "A primary key column is of a kind that cannot be compared.");
            return;
        }

        string KeyOf(string[] row) => string.Join('\u001f', key.Select(k => Normalize(row[k.Index], k.IgnoreCase)));
        string KeyText(string[] row) => string.Join(", ", key.Select(k => SqlLiteral.Display(row[k.Index])));
        string Json(string[] row) => JsonSerializer.Serialize(
            columns.Select((c, i) => (c.Alpha.Name, Value: row[i])).ToDictionary(p => p.Name, p => p.Value));

        long read = 0;
        void Count()
        {
            if (++read % 1000 == 0) progress(read);
        }

        var alphaRows = new Dictionary<string, string[]>();
        await ReadAsync(alphaConnection, alpha, columns.Select(c => c.Alpha).ToList(), row =>
        {
            Count();
            alphaRows.Add(KeyOf(row), row);
        }, cancel);

        long identical = 0, different = 0, betaOnly = 0;
        await ReadAsync(betaConnection, beta, columns.Select(c => c.Beta).ToList(), row =>
        {
            Count();
            if (!alphaRows.Remove(KeyOf(row), out var other))
            {
                betaOnly++;
                item.Rows.Add(new RowDiff { Status = ItemStatus.BetaOnly, KeyText = KeyText(row), BetaJson = Json(row) });
            }
            else if (other.SequenceEqual(row, StringComparer.Ordinal))
            {
                identical++;
            }
            else
            {
                different++;
                item.Rows.Add(new RowDiff
                {
                    Status = ItemStatus.Different, KeyText = KeyText(row), AlphaJson = Json(other), BetaJson = Json(row)
                });
            }
        }, cancel);

        item.Rows.AddRange(alphaRows.Values.Select(row =>
            new RowDiff { Status = ItemStatus.AlphaOnly, KeyText = KeyText(row), AlphaJson = Json(row) }));

        item.IdenticalRows = identical;
        item.DifferentRows = different;
        item.AlphaOnlyRows = alphaRows.Count;
        item.BetaOnlyRows = betaOnly;
        item.Status = item.Rows.Count == 0 ? ItemStatus.Identical : ItemStatus.Different;
        item.Note = notes.Count == 0 ? null : string.Join(" ", notes);
    }

    private static bool IgnoresCase(ColumnInfo column) =>
        column.Collation?.Contains("_CI", StringComparison.OrdinalIgnoreCase) == true;

    // SQL Server ignores trailing spaces in keys, and case too under a _CI collation.
    private static string Normalize(string literal, bool ignoreCase)
    {
        if (!literal.StartsWith("N'")) return literal;
        var text = literal[2..^1].TrimEnd(' ');
        return ignoreCase ? text.ToUpperInvariant() : text;
    }

    public static async Task ReadAsync(
        string connectionString, TableInfo table, List<ColumnInfo> columns,
        Action<string[]> add, CancellationToken cancel)
    {
        await using var connection = await OpenAsync(connectionString, cancel);
        await ReadAsync(connection, table, columns, add, cancel);
    }

    /// <summary>Each row as SQL literals, in the order of the columns given.</summary>
    private static async Task ReadAsync(
        SqlConnection connection, TableInfo table, List<ColumnInfo> columns,
        Action<string[]> add, CancellationToken cancel)
    {
        // These types are read in a form that needs no extra libraries and can be inserted again.
        var select = string.Join(", ", columns.Select(c =>
            c.IsAssemblyType ? $"CAST({SqlLiteral.Name(c.Name)} AS varbinary(max))"
            : c.TypeName == "xml" ? $"CONVERT(nvarchar(max), {SqlLiteral.Name(c.Name)})"
            : SqlLiteral.Name(c.Name)));
        var types = columns.Select(c => c.IsAssemblyType ? "varbinary" : c.TypeName).ToArray();

        await using var command = new SqlCommand($"SELECT {select} {From(table)}", connection) { CommandTimeout = 0 };
        // Without this, closing the reader after a cancel waits for all remaining rows.
        await using var registration = cancel.Register(command.Cancel);
        await using var reader = await command.ExecuteReaderAsync(cancel);

        while (await reader.ReadAsync(cancel))
        {
            var row = new string[types.Length];
            for (var i = 0; i < row.Length; i++) row[i] = SqlLiteral.Read(reader, i, types[i]);
            add(row);
        }
    }
}
