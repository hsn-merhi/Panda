namespace Panda.Models;

public class Connection
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string EncryptedConnectionString { get; set; } = "";
}
