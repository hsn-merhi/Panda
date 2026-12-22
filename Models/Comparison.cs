namespace Panda.Models;

public class Comparison
{
    public long Id { get; set; }
    public string RunUtc { get; set; } = "";
    public long AlphaConnectionId { get; set; }
    public long BetaConnectionId { get; set; }
    public string AlphaLabel { get; set; } = "";
    public string BetaLabel { get; set; } = "";
    public bool IncludeProcedures { get; set; }
    public bool IncludeTables { get; set; }
    public bool IncludeData { get; set; }
    public bool IgnoreWhitespaceComments { get; set; }
    public ComparisonState State { get; set; }
    public string? ExcludedTables { get; set; } // JSON list, for running again
}

public class ComparisonItem
{
    public long Id { get; set; }
    public long ComparisonId { get; set; }
    public ItemKind Kind { get; set; }
    public string SchemaName { get; set; } = "";
    public string ObjectName { get; set; } = "";
    public ItemStatus Status { get; set; }
    public string? Note { get; set; }
    public string? AlphaText { get; set; }
    public string? BetaText { get; set; }
    public long? IdenticalRows { get; set; }
    public long? DifferentRows { get; set; }
    public long? AlphaOnlyRows { get; set; }
    public long? BetaOnlyRows { get; set; }

    /// <summary>Differing rows of a data item, filled while comparing.</summary>
    public List<RowDiff> Rows { get; } = [];
}

public class RowDiff
{
    public long ItemId { get; set; }
    public ItemStatus Status { get; set; }
    public string KeyText { get; set; } = "";
    public string? AlphaJson { get; set; } // column name -> SQL literal
    public string? BetaJson { get; set; }
}
