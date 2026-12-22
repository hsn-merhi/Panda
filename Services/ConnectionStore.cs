using System.Security.Cryptography;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Panda.Models;

namespace Panda.Services;

public class ConnectionStore(Database database, IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("Panda.ConnectionString");

    public IReadOnlyList<Connection> All()
    {
        using var db = database.Open();
        return db.Query<Connection>("SELECT * FROM Connections ORDER BY Name COLLATE NOCASE").AsList();
    }

    public Connection? Find(long id)
    {
        using var db = database.Open();
        return db.QuerySingleOrDefault<Connection>("SELECT * FROM Connections WHERE Id = @id", new { id });
    }

    /// <summary>Null when the saved value cannot be decrypted, for example after the keys were deleted.</summary>
    public string? Decrypt(Connection connection)
    {
        try
        {
            return _protector.Unprotect(connection.EncryptedConnectionString);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public long Save(long? id, string name, string connectionString)
    {
        var values = new
        {
            id,
            name,
            secret = _protector.Protect(connectionString),
            now = DateTime.UtcNow.ToString("O")
        };

        using var db = database.Open();

        if (id is not null && db.Execute(
                "UPDATE Connections SET Name = @name, EncryptedConnectionString = @secret, LastUsedUtc = @now WHERE Id = @id",
                values) == 1)
        {
            return id.Value;
        }

        return db.ExecuteScalar<long>(
            "INSERT INTO Connections (Name, EncryptedConnectionString, LastUsedUtc) VALUES (@name, @secret, @now) RETURNING Id",
            values);
    }

    public void Delete(long id)
    {
        using var db = database.Open();
        db.Execute("DELETE FROM Connections WHERE Id = @id", new { id });
    }
}
