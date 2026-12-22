namespace Panda.Models.ViewModels;

/// <summary>One line of the history panel.</summary>
public class HistoryEntry
{
    public long Id { get; set; }
    public string RunUtc { get; set; } = "";
    public string AlphaLabel { get; set; } = "";
    public string BetaLabel { get; set; } = "";
    public ComparisonState State { get; set; }
    public long Identical { get; set; }
    public long AlphaOnly { get; set; }
    public long BetaOnly { get; set; }
    public long Different { get; set; }
    public long NotCompared { get; set; }
}
