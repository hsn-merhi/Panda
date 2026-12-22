using Dapper;
using Microsoft.Data.SqlClient;

namespace Panda.Services;

/// <summary>Definition is null when SQL Server does not give it out; Note says why.</summary>
public class ProcedureInfo
{
    public string SchemaName { get; set; } = "";
    public string ObjectName { get; set; } = "";
    public string? Definition { get; set; }
    public string? Note { get; set; }
    public bool AnsiNulls { get; set; }
    public bool QuotedIdentifier { get; set; }
}

public class ColumnInfo
{
    public string SchemaName { get; set; } = "";
    public string TableName { get; set; } = "";
    public string Name { get; set; } = "";
    public string TypeName { get; set; } = "";
    public bool IsAssemblyType { get; set; }
    public int MaxLength { get; set; }
    public int Precision { get; set; }
    public int Scale { get; set; }
    public bool IsComputed { get; set; }
    public bool IsIdentity { get; set; }
    public bool IsGenerated { get; set; }
    public string? Collation { get; set; }
    public int? KeyOrdinal { get; set; } // position in the primary key, if part of it
}

public record TableInfo(string SchemaName, string TableName, List<ColumnInfo> Columns)
{
    public List<ColumnInfo> Key => Columns.Where(c => c.KeyOrdinal is not null).OrderBy(c => c.KeyOrdinal).ToList();
}

public class ForeignKeyInfo
{
    public string ChildSchema { get; set; } = "";
    public string ChildTable { get; set; } = "";
    public string ParentSchema { get; set; } = "";
    public string ParentTable { get; set; } = "";
}

public class SchemaReader
{
    public async Task<List<ForeignKeyInfo>> ForeignKeysAsync(string connectionString, CancellationToken cancel)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancel);

        var rows = await connection.QueryAsync<ForeignKeyInfo>(new CommandDefinition("""
            SELECT SCHEMA_NAME(c.schema_id) AS ChildSchema, c.name AS ChildTable,
                   SCHEMA_NAME(p.schema_id) AS ParentSchema, p.name AS ParentTable
            FROM sys.foreign_keys fk
            JOIN sys.tables c ON c.object_id = fk.parent_object_id
            JOIN sys.tables p ON p.object_id = fk.referenced_object_id
            """, commandTimeout: 120, cancellationToken: cancel));

        return rows.AsList();
    }

    public async Task<List<TableInfo>> TablesAsync(string connectionString, CancellationToken cancel)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancel);

        var columns = await connection.QueryAsync<ColumnInfo>(new CommandDefinition("""
            SELECT s.name AS SchemaName,
                   t.name AS TableName,
                   c.name AS Name,
                   CASE WHEN ty.is_assembly_type = 1 THEN ty.name ELSE TYPE_NAME(c.system_type_id) END AS TypeName,
                   ty.is_assembly_type AS IsAssemblyType,
                   CAST(c.max_length AS int) AS MaxLength,
                   CAST(c.precision AS int) AS [Precision],
                   CAST(c.scale AS int) AS Scale,
                   c.is_computed AS IsComputed,
                   c.is_identity AS IsIdentity,
                   CAST(CASE WHEN c.generated_always_type = 0 THEN 0 ELSE 1 END AS bit) AS IsGenerated,
                   c.collation_name AS Collation,
                   CAST(ic.key_ordinal AS int) AS KeyOrdinal
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            LEFT JOIN sys.indexes i ON i.object_id = t.object_id AND i.is_primary_key = 1
            LEFT JOIN sys.index_columns ic
                   ON ic.object_id = t.object_id AND ic.index_id = i.index_id AND ic.column_id = c.column_id
            WHERE t.is_ms_shipped = 0
              AND t.temporal_type <> 1          -- history tables
              AND t.name <> 'sysdiagrams'
            ORDER BY s.name, t.name, c.column_id
            """, commandTimeout: 120, cancellationToken: cancel));

        return columns
            .GroupBy(c => (c.SchemaName, c.TableName))
            .Select(g => new TableInfo(g.Key.SchemaName, g.Key.TableName, g.ToList()))
            .ToList();
    }

    public async Task<List<ProcedureInfo>> ProceduresAsync(string connectionString, CancellationToken cancel)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancel);

        var rows = await connection.QueryAsync<ProcedureInfo>(new CommandDefinition("""
            SELECT s.name AS SchemaName,
                   p.name AS ObjectName,
                   m.definition AS Definition,
                   ISNULL(m.uses_ansi_nulls, 1) AS AnsiNulls,
                   ISNULL(m.uses_quoted_identifier, 1) AS QuotedIdentifier,
                   CASE
                       WHEN m.definition IS NOT NULL THEN NULL
                       WHEN p.type = 'PC' THEN 'CLR procedure: it has no SQL definition.'
                       WHEN OBJECTPROPERTY(p.object_id, 'IsEncrypted') = 1 THEN 'The procedure is encrypted.'
                       ELSE 'The definition cannot be read with this login.'
                   END AS Note
            FROM sys.procedures p
            JOIN sys.schemas s ON s.schema_id = p.schema_id
            LEFT JOIN sys.sql_modules m ON m.object_id = p.object_id
            WHERE p.is_ms_shipped = 0
            ORDER BY s.name, p.name
            """, commandTimeout: 120, cancellationToken: cancel));

        return rows.AsList();
    }
}
