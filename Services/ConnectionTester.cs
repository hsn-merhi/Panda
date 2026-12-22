using Dapper;
using Microsoft.Data.SqlClient;

namespace Panda.Services;

public record TestResult(bool Ok, string Message, bool Warning = false);

public class ConnectionTester
{
    public async Task<TestResult> TestAsync(string connectionString, CancellationToken cancel)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = 15, Pooling = false };
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancel);

            var canView = await connection.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION')", cancellationToken: cancel));

            var message = $"Connected. SQL Server {connection.ServerVersion}.";
            return canView == 1
                ? new TestResult(true, message)
                : new TestResult(true, $"{message} This login lacks VIEW DEFINITION, so some objects may look missing.", true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new TestResult(false, error.Message);
        }
    }
}
