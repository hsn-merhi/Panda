using Microsoft.Data.SqlClient;
using Panda.Models.ViewModels;

namespace Panda.Services;

/// <summary>Turns dialog input into a connection string, and back.</summary>
public class ConnectionStringFactory(ConnectionStore store)
{
    /// <summary>The string built from the input alone. No saved password is added.</summary>
    public SqlConnectionStringBuilder Parse(ConnectionInput input)
    {
        var builder = new SqlConnectionStringBuilder(input.ConnectionString ?? "");
        if (input.Mode != "form") return builder;

        SetOrRemove(builder, "Data Source", input.Server);
        SetOrRemove(builder, "Initial Catalog", input.Database);
        builder.Remove("Authentication");

        if (input.Authentication == "windows")
        {
            builder.IntegratedSecurity = true;
            builder.Remove("User ID");
            builder.Remove("Password");
        }
        else
        {
            builder.Remove("Integrated Security");
            SetOrRemove(builder, "User ID", input.User);
            if (!string.IsNullOrEmpty(input.Password)) builder.Password = input.Password;
        }

        if (!input.Encrypt) builder.Encrypt = SqlConnectionEncryptOption.Optional;
        else if (builder.Encrypt != SqlConnectionEncryptOption.Strict) builder.Encrypt = SqlConnectionEncryptOption.Mandatory;

        builder.TrustServerCertificate = input.TrustServerCertificate;
        return builder;
    }

    /// <summary>The string to save or test. A blank password keeps the saved one.</summary>
    public string Resolve(ConnectionInput input)
    {
        if (string.IsNullOrEmpty(input.Mode)) return Saved(input.Id)
            ?? throw new ArgumentException("This saved connection cannot be read. Edit it and enter it again.");

        var builder = Parse(input);

        if (!builder.IntegratedSecurity && builder.Password.Length == 0 && Saved(input.Id) is { } saved)
        {
            var old = new SqlConnectionStringBuilder(saved);
            if (old.Password.Length > 0) builder.Password = old.Password;
        }

        if (builder.DataSource.Length == 0) throw new ArgumentException("Enter a server.");
        if (builder.InitialCatalog.Length == 0) throw new ArgumentException("Enter a database.");

        return builder.ConnectionString;
    }

    private string? Saved(long? id) =>
        id is { } value && store.Find(value) is { } connection ? store.Decrypt(connection) : null;

    private static void SetOrRemove(SqlConnectionStringBuilder builder, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) builder.Remove(key);
        else builder[key] = value.Trim();
    }
}
