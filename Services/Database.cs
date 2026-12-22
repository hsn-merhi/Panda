using Dapper;
using Microsoft.Data.Sqlite;
using Panda.Models;

namespace Panda.Services;

/// <summary>Panda's own SQLite file.</summary>
public class Database
{
    private readonly string _connectionString;

    public Database(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataFolder, "panda.db"),
            ForeignKeys = true
        }.ToString();

        using var db = Open();
        db.Execute("""
            CREATE TABLE IF NOT EXISTS Connections (
                Id                        INTEGER PRIMARY KEY AUTOINCREMENT,
                Name                      TEXT NOT NULL,
                EncryptedConnectionString TEXT NOT NULL,
                LastUsedUtc               TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Comparisons (
                Id                       INTEGER PRIMARY KEY AUTOINCREMENT,
                RunUtc                   TEXT    NOT NULL,
                AlphaConnectionId        INTEGER NOT NULL,
                BetaConnectionId         INTEGER NOT NULL,
                AlphaLabel               TEXT    NOT NULL,
                BetaLabel                TEXT    NOT NULL,
                IncludeProcedures        INTEGER NOT NULL,
                IncludeTables            INTEGER NOT NULL,
                IncludeData              INTEGER NOT NULL,
                IgnoreWhitespaceComments INTEGER NOT NULL,
                State                    INTEGER NOT NULL,
                ExcludedTables           TEXT
            );

            CREATE TABLE IF NOT EXISTS Items (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                ComparisonId  INTEGER NOT NULL REFERENCES Comparisons(Id) ON DELETE CASCADE,
                Kind          INTEGER NOT NULL,
                SchemaName    TEXT    NOT NULL,
                ObjectName    TEXT    NOT NULL,
                Status        INTEGER NOT NULL,
                Note          TEXT,
                AlphaText     TEXT,
                BetaText      TEXT,
                IdenticalRows INTEGER,
                DifferentRows INTEGER,
                AlphaOnlyRows INTEGER,
                BetaOnlyRows  INTEGER
            );

            CREATE INDEX IF NOT EXISTS IX_Items_Comparison ON Items (ComparisonId);

            CREATE TABLE IF NOT EXISTS RowDiffs (
                Id        INTEGER PRIMARY KEY AUTOINCREMENT,
                ItemId    INTEGER NOT NULL REFERENCES Items(Id) ON DELETE CASCADE,
                Status    INTEGER NOT NULL,
                KeyText   TEXT    NOT NULL,
                AlphaJson TEXT,
                BetaJson  TEXT
            );

            CREATE INDEX IF NOT EXISTS IX_RowDiffs_Item ON RowDiffs (ItemId, Status);
            """);

        // Columns added after a database may already exist.
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM pragma_table_info('Comparisons') WHERE name = 'ExcludedTables'") == 0)
            db.Execute("ALTER TABLE Comparisons ADD COLUMN ExcludedTables TEXT");

        // A run still marked as running was cut off when the app last closed.
        db.Execute("UPDATE Comparisons SET State = @cancelled WHERE State = @running",
            new { cancelled = (int)ComparisonState.Cancelled, running = (int)ComparisonState.Running });
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
