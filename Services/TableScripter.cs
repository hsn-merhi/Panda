using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Management.Common;
using Microsoft.SqlServer.Management.Smo;

namespace Panda.Services;

/// <summary>Scripts the tables of one database with SMO, over one connection.</summary>
public sealed class TableScripter : IDisposable
{
    private readonly SqlConnection _connection;
    private readonly ScriptingOptions _options = new()
    {
        SchemaQualify = true,
        DriPrimaryKey = true,
        DriForeignKeys = true,
        DriUniqueKeys = true,
        DriChecks = true,
        DriDefaults = true,
        Indexes = true,
        XmlIndexes = true,
        SpatialIndexes = true,
        DriIncludeSystemNames = false, // random names would look like differences
        NoFileGroup = true
    };

    public IReadOnlyList<Table> Tables { get; }

    public TableScripter(string connectionString)
    {
        // SMO may reopen the connection, so it has to keep the password.
        var builder = new SqlConnectionStringBuilder(connectionString) { PersistSecurityInfo = true };
        _connection = new SqlConnection(builder.ConnectionString);

        try
        {
            _connection.Open();
            var server = new Server(new ServerConnection(_connection));
            server.ConnectionContext.StatementTimeout = 120;
            server.SetDefaultInitFields(typeof(Table), "IsSystemObject", "TemporalType");

            var database = server.Databases[_connection.Database]
                ?? throw new InvalidOperationException($"Database {_connection.Database} was not found.");

            // Without this, SMO asks the server for every table separately.
            database.PrefetchObjects(typeof(Table), _options);

            Tables = database.Tables.Cast<Table>()
                .Where(table => !table.IsSystemObject && table.TemporalType != TableTemporalType.HistoryTable)
                .ToList();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    public bool Connected => _connection.State == System.Data.ConnectionState.Open;

    /// <summary>
    /// The CREATE TABLE statement first, then the rest in a fixed order, so that the order
    /// in which constraints and indexes were created does not count as a difference.
    /// </summary>
    public string Script(Table table)
    {
        var statements = table.Script(_options).Cast<string>()
            .Select(statement => statement.ReplaceLineEndings("\n").Trim())
            .ToList();

        var create = statements.FindIndex(s => s.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase));
        var head = statements.Take(create + 1);
        var rest = statements.Skip(create + 1).Order(StringComparer.Ordinal);

        return string.Join("\nGO\n", head.Concat(rest));
    }

    /// <summary>
    /// Statements in the order they can run, with foreign keys apart so that a script
    /// with several tables can add them after all the tables exist.
    /// </summary>
    public (List<string> Table, List<string> ForeignKeys) ScriptForExport(Table table)
    {
        // Constraints named by the system get new names on the target, so a statement
        // that switches one on by its old name would fail.
        var systemNamed = table.ForeignKeys.Cast<ForeignKey>().Where(k => k.IsSystemNamed).Select(k => k.Name)
            .Concat(table.Checks.Cast<Check>().Where(c => c.IsSystemNamed).Select(c => c.Name))
            .Select(name => $"CHECK CONSTRAINT {SqlLiteral.Name(name)}")
            .ToList();
        var foreignKeyNames = table.ForeignKeys.Cast<ForeignKey>().Select(k => SqlLiteral.Name(k.Name)).ToList();

        var statements = table.Script(_options).Cast<string>()
            .Select(statement => statement.ReplaceLineEndings("\n").Trim())
            .Where(statement => !(IsAlter(statement) && systemNamed.Any(statement.Contains)))
            .ToList();

        bool IsForeignKey(string statement) => IsAlter(statement)
            && (statement.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase)
                || foreignKeyNames.Any(name => statement.Contains($"CONSTRAINT {name}")));

        return (statements.Where(s => !IsForeignKey(s)).ToList(), statements.Where(IsForeignKey).ToList());
    }

    private static bool IsAlter(string statement) =>
        statement.StartsWith("ALTER TABLE", StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _connection.Dispose();
}
