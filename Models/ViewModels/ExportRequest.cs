namespace Panda.Models.ViewModels;

public class ExportRequest
{
    public long ComparisonId { get; set; }
    public string Source { get; set; } = "alpha"; // or "beta"
    public List<long> ItemIds { get; set; } = [];
    public InsertMode Mode { get; set; } // for table data only
}
