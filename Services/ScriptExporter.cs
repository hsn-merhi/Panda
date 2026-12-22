using Microsoft.SqlServer.Management.Smo;
using Panda.Models;

namespace Panda.Services;

public record ExportResult(string Script, List<string> Warnings);

/// <summary>
/// Builds one script for the chosen items from the live database:
/// schemas first, then tables, then their foreign keys, then procedures.
/// </summary>
public class ScriptExporter(SchemaReader reader, DataScriptWriter dataWriter)
{
    public async Task<ExportResult> ExportAsync(
        string connectionString, string? otherConnectionString, IReadOnlyList<ComparisonItem> items,
        InsertMode mode, string source, CancellationToken cancel)
    {
        var warnings = new List<string>();
        var tables = new List<string>();
        var foreignKeys = new List<string>();
        var procedures = new List<string>();
        var schemas = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        ScriptTables(connectionString, Of(ItemKind.Table), tables, foreignKeys, schemas, warnings, cancel);

        var wanted = Of(ItemKind.Procedure);
        if (wanted.Count > 0)
        {
            var found = await reader.ProceduresAsync(connectionString, cancel);
            foreach (var item in wanted)
            {
                var procedure = Find(found, item, p => (p.SchemaName, p.ObjectName));
                if (procedure is null) warnings.Add($"Skipped {Name(item)}: not in {source}.");
                else if (procedure.Definition is null) warnings.Add($"Skipped {Name(item)}: {procedure.Note}");
                else
                {
                    schemas.Add(procedure.SchemaName);
                    procedures.Add(ProcedureScript.Build(procedure));
                }
            }
        }

        var parts = new List<string>();
        parts.AddRange(schemas.Where(s => !s.Equals("dbo", StringComparison.OrdinalIgnoreCase)).Select(Schema));
        parts.AddRange(tables);
        parts.AddRange(foreignKeys);
        parts.AddRange(procedures);

        var rows = Of(ItemKind.Data);
        var data = rows.Count == 0 ? ""
            : await dataWriter.WriteAsync(connectionString, otherConnectionString, rows, mode, warnings, cancel);
        if (data.Length > 0) parts.Add(data);

        var header = new List<string> { $"-- Panda export from {source}, {DateTime.Now:yyyy-MM-dd HH:mm}" };
        if (tables.Count > 0) header.Add("-- Table scripts create tables. They do not change tables that already exist.");
        if (foreignKeys.Count > 0) header.Add("-- The tables that foreign keys point to must exist or be in this script.");
        if (data.Length > 0)
        {
            header.Add($"-- Data option: {mode}. The data part runs in one transaction. Triggers on the target still fire.");
            header.Add("-- Run in SSMS, or with: sqlcmd -x (so that $( ... ) inside values is left alone).");
            if (mode == InsertMode.DeleteThenInsert)
                header.Add("-- WARNING: deleting a row also deletes child rows where a foreign key has ON DELETE CASCADE.");
        }
        header.AddRange(warnings.Select(w => $"-- {w}".ReplaceLineEndings(" ")));

        return new ExportResult(
            string.Join("\n", header) + "\n\n" + string.Join("\n\n", parts) + "\n", warnings);

        List<ComparisonItem> Of(ItemKind kind) => items.Where(i => i.Kind == kind).ToList();
    }

    private static void ScriptTables(
        string connectionString, List<ComparisonItem> wanted, List<string> tables, List<string> foreignKeys,
        SortedSet<string> schemas, List<string> warnings, CancellationToken cancel)
    {
        if (wanted.Count == 0) return;

        using var scripter = new TableScripter(connectionString);
        foreach (var item in wanted)
        {
            cancel.ThrowIfCancellationRequested();
            var table = Find(scripter.Tables, item, t => (t.Schema, t.Name));
            if (table is null)
            {
                warnings.Add($"Skipped {Name(item)}: not in the source database.");
                continue;
            }

            var (main, keys) = scripter.ScriptForExport(table);
            schemas.Add(table.Schema);
            tables.Add(Batches(main));
            if (keys.Count > 0) foreignKeys.Add(Batches(keys));
        }
    }

    private static string Batches(IEnumerable<string> statements) =>
        string.Join("\n", statements.Select(s => $"{s}\nGO"));

    private static string Schema(string name)
    {
        var quoted = name.Replace("'", "''");
        var bracketed = SqlLiteral.Name(name).Replace("'", "''");
        return $"IF SCHEMA_ID(N'{quoted}') IS NULL EXEC(N'CREATE SCHEMA {bracketed}');\nGO";
    }

    private static string Name(ComparisonItem item) => $"{item.SchemaName}.{item.ObjectName}";

    // An exact name first, for case-sensitive databases; otherwise ignoring case.
    private static T? Find<T>(IEnumerable<T> all, ComparisonItem item, Func<T, (string Schema, string Name)> key)
        where T : class
    {
        var target = (item.SchemaName, item.ObjectName);
        return all.FirstOrDefault(x => key(x) == target)
            ?? all.FirstOrDefault(x =>
                key(x).Schema.Equals(item.SchemaName, StringComparison.OrdinalIgnoreCase)
                && key(x).Name.Equals(item.ObjectName, StringComparison.OrdinalIgnoreCase));
    }
}
