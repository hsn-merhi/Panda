namespace Panda.Models.ViewModels;

public class CompareRequest
{
    public long AlphaId { get; set; }
    public long BetaId { get; set; }
    public bool Procedures { get; set; }
    public bool Tables { get; set; }
    public bool Data { get; set; }
    public List<string> ExcludedTables { get; set; } = []; // "schema.name"
    public bool IgnoreWhitespaceComments { get; set; }
}
