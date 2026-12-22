namespace Panda.Models.ViewModels;

/// <summary>What the connection dialog sends. Mode says which tab is the source.</summary>
public class ConnectionInput
{
    public long? Id { get; set; }
    public string? Name { get; set; }
    public string? Mode { get; set; }              // "paste" or "form"; empty = use the saved string
    public string? ConnectionString { get; set; }  // in form mode it keeps settings the form does not show
    public string? Server { get; set; }
    public string? Database { get; set; }
    public string? Authentication { get; set; }    // "sql" or "windows"
    public string? User { get; set; }
    public string? Password { get; set; }
    public bool Encrypt { get; set; }
    public bool TrustServerCertificate { get; set; }
}
