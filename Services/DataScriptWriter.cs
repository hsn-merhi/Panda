using System.Text;
using Panda.Models;

namespace Panda.Services;

/// <summary>
/// Writes the rows of tables as one script that runs in a single transaction.
/// Parent tables come first; with "delete then insert" all deletes run first, children before parents.
/// </summary>
public class DataScriptWriter(SchemaReader reader, IConfiguration configuration)
{
    private const int BatchSize = 500;
    private readonly long _rowLimit = configuration.GetValue("Panda:DataRowLimit", 200_000L);

    private record Plan(TableInfo Table, List<ColumnInfo> Columns, List<string[]> Rows);

    /// <summary>Returns an empty string when no table could be scripted.</summary>
    public async Task<string> WriteAsync(
        string source, string? other, IReadOnlyList<ComparisonItem> items, InsertMode mode,
        List<string> warnings, CancellationToken cancel)
    {
        var tables = await reader.TablesAsync(source, cancel);
        var edges = await reader.ForeignKeysAsync(source, cancel);
        var otherTables = await OtherTablesAsync(other, warnings, cancel);

        var chosen = new List<TableInfo>();
        foreach (var item in items)
        {
            var table = tables.FirstOrDefault(t => t.SchemaName == item.SchemaName && t.TableName == item.ObjectName)
                ?? tables.FirstOrDefault(t => Same(t, item.SchemaName, item.ObjectName));
            if (table is null) warnings.Add($"Skipped data of {item.SchemaName}.{item.ObjectName}: not in the source.");
            else chosen.Add(table);
        }

        var (ordered, cycles) = Order(chosen, edges);
        var plans = new List<Plan>();

        foreach (var table in ordered)
        {
            var name = $"{table.SchemaName}.{table.TableName}";
            var columns = table.Columns.Where(c => !DataComparer.Skipped(c)).ToList();
            var keys = table.Key;

            if (mode != InsertMode.Insert && (keys.Count == 0 || keys.Any(k => !columns.Contains(k))))
            {
                warnings.Add($"Skipped data of {name}: this option needs a primary key that can be written.");
                continue;
            }
            if (columns.Count == 0)
            {
                warnings.Add($"Skipped data of {name}: it has no columns that can be written.");
                continue;
            }

            foreach (var column in table.Columns.Where(c => c.TypeName == "sql_variant"))
                warnings.Add($"{name}.{column.Name} is left out: sql_variant values cannot be written.");

            if (otherTables?.FirstOrDefault(t => Same(t, table.SchemaName, table.TableName)) is { } twin)
            {
                var missing = columns
                    .Where(c => !twin.Columns.Any(o => o.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)))
                    .Select(c => c.Name)
                    .ToList();
                if (missing.Count > 0)
                    warnings.Add($"{name}: the other database lacks {string.Join(", ", missing)}. The script would fail there.");
            }

            var rows = new List<string[]>();
            var tooLarge = false;
            await DataComparer.ReadAsync(source, table, columns, row =>
            {
                if (rows.Count < _rowLimit) rows.Add(row);
                else tooLarge = true;
            }, cancel);

            if (tooLarge) warnings.Add($"Skipped data of {name}: more than {_rowLimit:N0} rows.");
            else if (rows.Count > 0) plans.Add(new Plan(table, columns, rows));
            else warnings.Add($"{name} has no rows.");
        }

        return plans.Count == 0 ? "" : Script(plans, cycles, mode);
    }

    private async Task<List<TableInfo>?> OtherTablesAsync(
        string? other, List<string> warnings, CancellationToken cancel)
    {
        try
        {
            if (other is not null) return await reader.TablesAsync(other, cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            // Only used to warn, so the export goes on without it.
        }

        warnings.Add("The other database could not be read, so missing columns were not checked.");
        return null;
    }

    private static bool Same(TableInfo table, string schema, string name) =>
        table.SchemaName.Equals(schema, StringComparison.OrdinalIgnoreCase)
        && table.TableName.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parents before children. A link that closes a cycle (a table pointing to itself included)
    /// cannot be satisfied by order, so it is returned to be switched off.
    /// </summary>
    private static (List<TableInfo> Ordered, List<(TableInfo Child, TableInfo Parent)> Cycles) Order(
        List<TableInfo> tables, List<ForeignKeyInfo> edges)
    {
        var ordered = new List<TableInfo>();
        var cycles = new List<(TableInfo, TableInfo)>();
        var open = new HashSet<TableInfo>();

        void Visit(TableInfo table)
        {
            if (ordered.Contains(table)) return;
            open.Add(table);

            foreach (var edge in edges.Where(e => e.ChildSchema == table.SchemaName && e.ChildTable == table.TableName))
            {
                var parent = tables.FirstOrDefault(t =>
                    t.SchemaName == edge.ParentSchema && t.TableName == edge.ParentTable);
                if (parent is null) continue;

                if (open.Contains(parent)) cycles.Add((table, parent));
                else Visit(parent);
            }

            open.Remove(table);
            ordered.Add(table);
        }

        foreach (var table in tables) Visit(table);
        return (ordered, cycles.Distinct().ToList());
    }

    private static string Script(List<Plan> plans, List<(TableInfo Child, TableInfo Parent)> cycles, InsertMode mode)
    {
        var script = new StringBuilder();
        var batch = 0;

        void Line(string text) => script.Append(text).Append('\n');

        // Stops everything that follows if the batch before did not run to its end.
        void Guard() => Line($"""
            IF @@TRANCOUNT = 0 OR NOT EXISTS (SELECT 1 FROM #panda_done WHERE Batch = {batch})
            BEGIN
                IF @@TRANCOUNT > 0 ROLLBACK;
                PRINT N'Panda: a step failed, so nothing was changed.';
                SET NOEXEC ON;
            END
            GO
            """.ReplaceLineEndings("\n"));

        void Batch(IEnumerable<string> statements)
        {
            Guard();
            foreach (var statement in statements) Line(statement);
            Line($"UPDATE #panda_done SET Batch = {++batch};");
            Line("GO");
        }

        void Batches(IEnumerable<string> statements)
        {
            foreach (var group in statements.Chunk(BatchSize)) Batch(group);
        }

        Line("""
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            IF OBJECT_ID(N'tempdb..#panda_done') IS NOT NULL DROP TABLE #panda_done;
            IF OBJECT_ID(N'tempdb..#panda_keys') IS NOT NULL DROP TABLE #panda_keys;
            CREATE TABLE #panda_done (Batch int NOT NULL);
            CREATE TABLE #panda_keys (TableName nvarchar(300) NOT NULL, KeyName sysname NOT NULL);
            GO
            BEGIN TRANSACTION;
            INSERT INTO #panda_done VALUES (0);
            GO
            """.ReplaceLineEndings("\n"));

        if (cycles.Count > 0)
        {
            // Looked up on the target, because constraint names can differ between databases.
            var find = cycles.Select(c =>
                $"INSERT INTO #panda_keys SELECT {Text(Name(c.Child))}, name FROM sys.foreign_keys " +
                $"WHERE parent_object_id = OBJECT_ID({Text(Name(c.Child))}) " +
                $"AND referenced_object_id = OBJECT_ID({Text(Name(c.Parent))}) AND is_disabled = 0;");
            Batch(find.Append(Switch("NOCHECK")));
        }

        if (mode == InsertMode.DeleteThenInsert)
        {
            foreach (var plan in plans.AsEnumerable().Reverse())
                Batches(plan.Rows.Select(row => $"DELETE FROM {Name(plan.Table)} WHERE {Where(plan, row)};"));
        }

        foreach (var plan in plans)
        {
            var table = Name(plan.Table);
            var identity = plan.Columns.Any(c => c.IsIdentity);
            var columns = string.Join(", ", plan.Columns.Select(c => SqlLiteral.Name(c.Name)));
            string Values(string[] row) => $"({string.Join(", ", row)})";
            string Insert(string[] row) => $"INSERT INTO {table} ({columns}) VALUES {Values(row)};";
            string IfMissing(string[] row) =>
                $"IF NOT EXISTS (SELECT 1 FROM {table} WHERE {Where(plan, row)})\n    {Insert(row)}";

            Line($"-- {plan.Table.SchemaName}.{plan.Table.TableName}: {plan.Rows.Count:N0} rows".ReplaceLineEndings(" "));
            if (identity) Batch([$"SET IDENTITY_INSERT {table} ON;"]);

            if (mode is InsertMode.Insert or InsertMode.DeleteThenInsert)
            {
                foreach (var group in plan.Rows.Chunk(BatchSize))
                    Batch([$"INSERT INTO {table} ({columns}) VALUES\n    {string.Join(",\n    ", group.Select(Values))};"]);
            }
            else if (mode == InsertMode.InsertIfNotExists)
            {
                Batches(plan.Rows.Select(IfMissing));
            }
            else
            {
                // Key and identity columns are never updated.
                var changeable = Enumerable.Range(0, plan.Columns.Count)
                    .Where(i => !plan.Columns[i].IsIdentity && plan.Columns[i].KeyOrdinal is null)
                    .ToList();

                Batches(plan.Rows.Select(row => changeable.Count == 0
                    ? IfMissing(row)
                    : $"UPDATE {table} SET {string.Join(", ", changeable.Select(i => $"{SqlLiteral.Name(plan.Columns[i].Name)} = {row[i]}"))} "
                      + $"WHERE {Where(plan, row)};\nIF @@ROWCOUNT = 0\n    {Insert(row)}"));
            }

            if (identity) Batch([$"SET IDENTITY_INSERT {table} OFF;"]);
        }

        if (cycles.Count > 0) Batch([Switch("WITH CHECK CHECK")]);

        Guard();
        Line("""
            COMMIT;
            PRINT N'Panda: all changes were saved.';
            GO
            SET NOEXEC OFF;
            GO
            """.ReplaceLineEndings("\n"));

        return script.ToString();
    }

    private static string Switch(string action) => $"""
        DECLARE @sql nvarchar(max) = N'';
        SELECT @sql += N'ALTER TABLE ' + TableName + N' {action} CONSTRAINT ' + QUOTENAME(KeyName) + N';' FROM #panda_keys;
        EXEC (@sql);
        """.ReplaceLineEndings("\n");

    private static string Name(TableInfo table) =>
        $"{SqlLiteral.Name(table.SchemaName)}.{SqlLiteral.Name(table.TableName)}";

    private static string Text(string value) => $"N'{value.Replace("'", "''")}'";

    private static string Where(Plan plan, string[] row) =>
        string.Join(" AND ", plan.Table.Key.Select(k => $"{SqlLiteral.Name(k.Name)} = {row[plan.Columns.IndexOf(k)]}"));
}
