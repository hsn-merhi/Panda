using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Panda.Models.ViewModels;
using Panda.Services;

namespace Panda.Controllers;

public class ConnectionsController(
    ConnectionStore store, ConnectionStringFactory factory, ConnectionTester tester) : Controller
{
    [HttpGet]
    public IActionResult List() => Json(store.All().Select(connection =>
    {
        var secret = store.Decrypt(connection);
        var builder = secret is null ? null : new SqlConnectionStringBuilder(secret);
        return new
        {
            connection.Id,
            connection.Name,
            Target = builder is null ? "cannot be read" : $"{builder.DataSource} / {builder.InitialCatalog}"
        };
    }));

    /// <summary>One connection for editing. The password is removed before it leaves the server.</summary>
    [HttpGet]
    public IActionResult Details(long id)
    {
        if (store.Find(id) is not { } connection) return NotFound();

        var builder = new SqlConnectionStringBuilder(store.Decrypt(connection) ?? "");
        builder.Remove("Password");
        return Json(Fields(builder, connection.Name));
    }

    /// <summary>Keeps the Paste and Form tabs in step.</summary>
    [HttpPost]
    public IActionResult Convert([FromBody] ConnectionInput input) =>
        Checked(() => Json(Fields(factory.Parse(input), input.Name)));

    [HttpPost]
    public IActionResult Save([FromBody] ConnectionInput input) => Checked(() =>
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new ArgumentException("Enter a name.");
        var id = store.Save(input.Id, input.Name.Trim(), factory.Resolve(input));
        return Json(new { id });
    });

    [HttpPost]
    public async Task<IActionResult> Test([FromBody] ConnectionInput input, CancellationToken cancel)
    {
        string connectionString;
        try
        {
            connectionString = factory.Resolve(input);
        }
        catch (Exception error) when (IsBadInput(error))
        {
            return Json(new TestResult(false, error.Message));
        }

        return Json(await tester.TestAsync(connectionString, cancel));
    }

    [HttpPost]
    public IActionResult Delete(long id)
    {
        store.Delete(id);
        return Ok();
    }

    private static object Fields(SqlConnectionStringBuilder builder, string? name) => new
    {
        Name = name,
        builder.ConnectionString,
        Server = builder.DataSource,
        Database = builder.InitialCatalog,
        Authentication = builder.IntegratedSecurity ? "windows" : "sql",
        User = builder.UserID,
        builder.Password,
        Encrypt = builder.Encrypt != SqlConnectionEncryptOption.Optional,
        builder.TrustServerCertificate,
        // The form only knows Windows and SQL logins. Other kinds are edited on the Paste tab.
        FormSupported = builder.Authentication is SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword
    };

    private IActionResult Checked(Func<IActionResult> action)
    {
        try
        {
            return action();
        }
        catch (Exception error) when (IsBadInput(error))
        {
            return BadRequest(new { error = error.Message });
        }
    }

    // SqlConnectionStringBuilder reports bad text with any of these.
    private static bool IsBadInput(Exception error) =>
        error is ArgumentException or FormatException or KeyNotFoundException;
}
