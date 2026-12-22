using Dapper;
using Panda.Models;
using Panda.Models.ViewModels;

namespace Panda.Services;

public class ComparisonStore(Database database)
{
    public long Add(Comparison comparison)
    {
        using var db = database.Open();
        return db.ExecuteScalar<long>("""
            INSERT INTO Comparisons (RunUtc, AlphaConnectionId, BetaConnectionId, AlphaLabel, BetaLabel,
                IncludeProcedures, IncludeTables, IncludeData, IgnoreWhitespaceComments, State, ExcludedTables)
            VALUES (@RunUtc, @AlphaConnectionId, @BetaConnectionId, @AlphaLabel, @BetaLabel,
                @IncludeProcedures, @IncludeTables, @IncludeData, @IgnoreWhitespaceComments, @State, @ExcludedTables)
            RETURNING Id
            """, comparison);
    }

    /// <summary>Saves items and their differing rows in one transaction.</summary>
    public void AddItems(long comparisonId, IReadOnlyList<ComparisonItem> items)
    {
        using var db = database.Open();
        using var transaction = db.BeginTransaction();

        foreach (var item in items)
        {
            item.ComparisonId = comparisonId;
            item.Id = db.ExecuteScalar<long>("""
                INSERT INTO Items (ComparisonId, Kind, SchemaName, ObjectName, Status, Note, AlphaText, BetaText,
                    IdenticalRows, DifferentRows, AlphaOnlyRows, BetaOnlyRows)
                VALUES (@ComparisonId, @Kind, @SchemaName, @ObjectName, @Status, @Note, @AlphaText, @BetaText,
                    @IdenticalRows, @DifferentRows, @AlphaOnlyRows, @BetaOnlyRows)
                RETURNING Id
                """, item, transaction);

            foreach (var row in item.Rows) row.ItemId = item.Id;
            db.Execute("""
                INSERT INTO RowDiffs (ItemId, Status, KeyText, AlphaJson, BetaJson)
                VALUES (@ItemId, @Status, @KeyText, @AlphaJson, @BetaJson)
                """, item.Rows, transaction);
        }

        transaction.Commit();
    }

    public void SetState(long comparisonId, ComparisonState state)
    {
        using var db = database.Open();
        db.Execute("UPDATE Comparisons SET State = @state WHERE Id = @comparisonId", new { state, comparisonId });
    }

    /// <summary>One page of differing rows, of one status or all, with the total for paging.</summary>
    public (List<RowDiff> Rows, int Total) Rows(long itemId, ItemStatus? status, int page, int size)
    {
        using var db = database.Open();
        const string where = "FROM RowDiffs WHERE ItemId = @itemId AND (@status IS NULL OR Status = @status)";
        var values = new { itemId, status = (int?)status, size, skip = (page - 1) * size };

        return (
            db.Query<RowDiff>($"SELECT * {where} ORDER BY Status DESC, Id LIMIT @size OFFSET @skip", values).AsList(),
            db.ExecuteScalar<int>($"SELECT COUNT(*) {where}", values));
    }

    public Comparison? Find(long id)
    {
        using var db = database.Open();
        return db.QuerySingleOrDefault<Comparison>("SELECT * FROM Comparisons WHERE Id = @id", new { id });
    }

    /// <summary>Finished comparisons, newest first, with how many items have each status.</summary>
    public IReadOnlyList<HistoryEntry> History()
    {
        using var db = database.Open();
        return db.Query<HistoryEntry>("""
            SELECT c.Id, c.RunUtc, c.AlphaLabel, c.BetaLabel, c.State,
                   COUNT(CASE WHEN i.Status = @identical   THEN 1 END) AS Identical,
                   COUNT(CASE WHEN i.Status = @alphaOnly   THEN 1 END) AS AlphaOnly,
                   COUNT(CASE WHEN i.Status = @betaOnly    THEN 1 END) AS BetaOnly,
                   COUNT(CASE WHEN i.Status = @different   THEN 1 END) AS Different,
                   COUNT(CASE WHEN i.Status = @notCompared THEN 1 END) AS NotCompared
            FROM Comparisons c
            LEFT JOIN Items i ON i.ComparisonId = c.Id
            WHERE c.State <> @running
            GROUP BY c.Id
            ORDER BY c.Id DESC
            """, new
        {
            identical = (int)ItemStatus.Identical,
            alphaOnly = (int)ItemStatus.AlphaOnly,
            betaOnly = (int)ItemStatus.BetaOnly,
            different = (int)ItemStatus.Different,
            notCompared = (int)ItemStatus.NotCompared,
            running = (int)ComparisonState.Running
        }).AsList();
    }

    /// <summary>Items and rows go with it.</summary>
    public void Delete(long id)
    {
        using var db = database.Open();
        db.Execute("DELETE FROM Comparisons WHERE Id = @id", new { id });
    }

    /// <summary>The list without the scripts, which can be large.</summary>
    public IReadOnlyList<ComparisonItem> Items(long comparisonId)
    {
        using var db = database.Open();
        return db.Query<ComparisonItem>("""
            SELECT Id, ComparisonId, Kind, SchemaName, ObjectName, Status, Note,
                   IdenticalRows, DifferentRows, AlphaOnlyRows, BetaOnlyRows
            FROM Items WHERE ComparisonId = @comparisonId ORDER BY Id
            """, new { comparisonId }).AsList();
    }

    public ComparisonItem? Item(long id)
    {
        using var db = database.Open();
        return db.QuerySingleOrDefault<ComparisonItem>("SELECT * FROM Items WHERE Id = @id", new { id });
    }
}
