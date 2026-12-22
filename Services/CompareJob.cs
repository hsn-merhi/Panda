using System.Text.Json;
using Panda.Models;

namespace Panda.Services;

public record JobStatus(
    bool Running = false, string Current = "", int Done = 0, int Total = 0,
    long? ComparisonId = null, ComparisonState? State = null, string? Error = null);

/// <summary>Runs one comparison at a time in the background.</summary>
public class CompareJob(SchemaReader reader, DataComparer data, ComparisonStore store, ILogger<CompareJob> logger)
{
    private readonly Lock _lock = new();
    private CancellationTokenSource? _cancel;
    private volatile JobStatus _status = new();

    public JobStatus Status => _status;

    public bool Start(Comparison comparison, string alpha, string beta)
    {
        lock (_lock)
        {
            if (_status.Running) return false;

            comparison.Id = store.Add(comparison);
            _cancel = new CancellationTokenSource();
            _status = new JobStatus(Running: true, Current: "Connecting", ComparisonId: comparison.Id);

            var token = _cancel.Token;
            _ = Task.Run(() => RunAsync(comparison, alpha, beta, token));
            return true;
        }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            if (_status.Running) _cancel?.Cancel();
        }
    }

    private async Task RunAsync(Comparison comparison, string alpha, string beta, CancellationToken cancel)
    {
        var items = new List<ComparisonItem>();
        var state = ComparisonState.Completed;
        string? error = null;

        try
        {
            if (comparison.IncludeProcedures)
                await CompareProceduresAsync(comparison, alpha, beta, items, cancel);
            if (comparison.IncludeTables)
                CompareTables(alpha, beta, items, cancel);
            if (comparison.IncludeData)
                await CompareDataAsync(comparison, alpha, beta, cancel);
        }
        catch (Exception exception)
        {
            // A cancelled SQL command can surface as SqlException, so ask the token.
            state = cancel.IsCancellationRequested ? ComparisonState.Cancelled : ComparisonState.Failed;
            if (state == ComparisonState.Failed)
            {
                error = exception.Message;
                logger.LogError(exception, "Comparison failed");
            }
        }

        try
        {
            store.AddItems(comparison.Id, items);
            store.SetState(comparison.Id, state);
        }
        catch (Exception exception)
        {
            state = ComparisonState.Failed;
            error = $"The result could not be saved: {exception.Message}";
            logger.LogError(exception, "Saving the comparison failed");
        }

        _status = _status with { Running = false, State = state, Error = error };
    }

    private async Task CompareProceduresAsync(
        Comparison comparison, string alpha, string beta, List<ComparisonItem> items, CancellationToken cancel)
    {
        _status = _status with { Current = "Reading procedures", Done = 0, Total = 0 };
        var alphaProcedures = await ReadAsync("Alpha", () => reader.ProceduresAsync(alpha, cancel), cancel);
        var betaProcedures = await ReadAsync("Beta", () => reader.ProceduresAsync(beta, cancel), cancel);
        var pairs = NameMatcher.Pair(alphaProcedures, betaProcedures, p => (p.SchemaName, p.ObjectName));

        var done = 0;
        foreach (var (a, b) in pairs)
        {
            cancel.ThrowIfCancellationRequested();
            var named = a ?? b!;
            _status = _status with
            {
                Current = $"{named.SchemaName}.{named.ObjectName}", Done = ++done, Total = pairs.Count
            };
            items.Add(ProcedureComparer.Compare(a, b, comparison.IgnoreWhitespaceComments));
        }
    }

    // Each table is saved as soon as it is done, so its rows do not pile up in memory.
    private async Task CompareDataAsync(
        Comparison comparison, string alpha, string beta, CancellationToken cancel)
    {
        _status = _status with { Current = "Reading tables", Done = 0, Total = 0 };
        var alphaTables = await ReadAsync("Alpha", () => reader.TablesAsync(alpha, cancel), cancel);
        var betaTables = await ReadAsync("Beta", () => reader.TablesAsync(beta, cancel), cancel);

        var excluded = JsonSerializer.Deserialize<HashSet<string>>(comparison.ExcludedTables ?? "[]")!;
        var pairs = NameMatcher.Pair(alphaTables, betaTables, t => (t.SchemaName, t.TableName))
            .Where(p => p.Alpha is null || p.Beta is null
                || !excluded.Contains($"{p.Alpha.SchemaName}.{p.Alpha.TableName}"))
            .ToList();

        var done = 0;
        foreach (var (a, b) in pairs)
        {
            cancel.ThrowIfCancellationRequested();
            var named = a ?? b!;
            var name = $"{named.SchemaName}.{named.TableName}";
            _status = _status with { Current = name, Done = ++done, Total = pairs.Count };

            var item = await data.CompareAsync(alpha, beta, a, b,
                rows => _status = _status with { Current = $"{name} · {rows:N0} rows" }, cancel);
            store.AddItems(comparison.Id, [item]);
        }
    }

    // SMO has no async calls and cannot be interrupted, so cancel takes effect between calls.
    private void CompareTables(string alpha, string beta, List<ComparisonItem> items, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        _status = _status with { Current = "Reading Alpha tables", Done = 0, Total = 0 };
        using var alphaScripter = Read("Alpha", () => new TableScripter(alpha), cancel);

        cancel.ThrowIfCancellationRequested();
        _status = _status with { Current = "Reading Beta tables" };
        using var betaScripter = Read("Beta", () => new TableScripter(beta), cancel);

        var pairs = NameMatcher.Pair(alphaScripter.Tables, betaScripter.Tables, t => (t.Schema, t.Name));

        var done = 0;
        foreach (var (a, b) in pairs)
        {
            cancel.ThrowIfCancellationRequested();
            var named = a ?? b!;
            _status = _status with { Current = $"{named.Schema}.{named.Name}", Done = ++done, Total = pairs.Count };
            items.Add(TableComparer.Compare(a, b, alphaScripter, betaScripter));
        }
    }

    private static T Read<T>(string side, Func<T> read, CancellationToken cancel)
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            // SMO wraps the useful message.
            throw new InvalidOperationException($"{side}: {exception.GetBaseException().Message}", exception);
        }
    }

    // Says which side an error came from.
    private static async Task<T> ReadAsync<T>(string side, Func<Task<T>> read, CancellationToken cancel)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{side}: {exception.Message}", exception);
        }
    }
}
