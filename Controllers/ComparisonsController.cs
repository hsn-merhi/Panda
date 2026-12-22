using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Panda.Models;
using Panda.Models.ViewModels;
using Panda.Services;

namespace Panda.Controllers;

public class ComparisonsController(
    CompareJob job, ComparisonStore comparisons, ConnectionStore connections, SchemaReader reader) : Controller
{
    private const int PageSize = 200;

    /// <summary>Tables present in both databases, for choosing which data to compare.</summary>
    [HttpGet]
    public async Task<IActionResult> Tables(long alphaId, long betaId, CancellationToken cancel)
    {
        if (Secret(alphaId) is not { } alpha) return Error("Choose a readable connection for Alpha.");
        if (Secret(betaId) is not { } beta) return Error("Choose a readable connection for Beta.");

        try
        {
            var pairs = NameMatcher.Pair(
                await reader.TablesAsync(alpha, cancel), await reader.TablesAsync(beta, cancel),
                t => (t.SchemaName, t.TableName));

            return Json(pairs
                .Where(p => p.Alpha is not null && p.Beta is not null)
                .Select(p => $"{p.Alpha!.SchemaName}.{p.Alpha.TableName}"));
        }
        catch (Exception error) when (error is SqlException or InvalidOperationException)
        {
            return Error(error.Message);
        }
    }

    [HttpPost]
    public IActionResult Run([FromBody] CompareRequest request)
    {
        if (!request.Procedures && !request.Tables && !request.Data) return Error("Tick something to compare.");
        if (Secret(request.AlphaId) is not { } alpha) return Error("Choose a readable connection for Alpha.");
        if (Secret(request.BetaId) is not { } beta) return Error("Choose a readable connection for Beta.");

        return Start(new Comparison
        {
            AlphaConnectionId = request.AlphaId,
            BetaConnectionId = request.BetaId,
            IncludeProcedures = request.Procedures,
            IncludeTables = request.Tables,
            IncludeData = request.Data,
            ExcludedTables = JsonSerializer.Serialize(request.ExcludedTables),
            IgnoreWhitespaceComments = request.IgnoreWhitespaceComments
        }, alpha, beta);
    }

    /// <summary>
    /// Repeats a saved comparison as a new one. The ids given here are used only
    /// in place of a connection that has since been removed.
    /// </summary>
    [HttpPost]
    public IActionResult RunAgain(long id, long? alphaId, long? betaId)
    {
        if (comparisons.Find(id) is not { } old) return Error("This comparison no longer exists.");

        if (connections.Find(old.AlphaConnectionId) is null) old.AlphaConnectionId = alphaId ?? 0;
        if (connections.Find(old.BetaConnectionId) is null) old.BetaConnectionId = betaId ?? 0;

        if (Secret(old.AlphaConnectionId) is not { } alpha)
            return Error("The Alpha connection is gone or cannot be read. Choose one for Alpha, then run again.");
        if (Secret(old.BetaConnectionId) is not { } beta)
            return Error("The Beta connection is gone or cannot be read. Choose one for Beta, then run again.");

        return Start(old, alpha, beta);
    }

    [HttpGet]
    public IActionResult History() => Json(comparisons.History());

    [HttpPost]
    public IActionResult Delete(long id)
    {
        if (job.Status is { Running: true } status && status.ComparisonId == id)
            return Error("This comparison is still running.");

        comparisons.Delete(id);
        return Ok();
    }

    // The job gives the comparison its own id when it saves it.
    private IActionResult Start(Comparison comparison, string alpha, string beta)
    {
        comparison.RunUtc = DateTime.UtcNow.ToString("O");
        comparison.AlphaLabel = Label(alpha);
        comparison.BetaLabel = Label(beta);
        comparison.State = ComparisonState.Running;

        return job.Start(comparison, alpha, beta) ? Ok() : Error("A comparison is already running.");
    }

    [HttpPost]
    public IActionResult Cancel()
    {
        job.Cancel();
        return Ok();
    }

    [HttpGet]
    public IActionResult Status() => Json(job.Status);

    [HttpGet]
    public IActionResult Result(long id)
    {
        if (comparisons.Find(id) is not { } comparison) return NotFound();

        return Json(new
        {
            comparison.RunUtc,
            comparison.AlphaLabel,
            comparison.BetaLabel,
            comparison.State,
            Items = comparisons.Items(id).Select(item => new
            {
                item.Id, item.Kind, item.SchemaName, item.ObjectName, item.Status, item.Note,
                item.DifferentRows, item.AlphaOnlyRows, item.BetaOnlyRows
            })
        });
    }

    [HttpGet]
    public IActionResult Diff(long id, ItemStatus? rows = null, int page = 1)
    {
        if (comparisons.Item(id) is not { } item) return NotFound();

        if (item.Kind == ItemKind.Data)
        {
            page = Math.Max(1, page);
            var (found, total) = comparisons.Rows(id, rows, page, PageSize);
            var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
            return PartialView("_RowDiffs", new RowsViewModel(item, found, rows, page, pages));
        }

        // The ignore option applies to procedures only: table scripts are compared as they are.
        var ignore = item.Kind == ItemKind.Procedure
            && (comparisons.Find(item.ComparisonId)?.IgnoreWhitespaceComments ?? false);
        var diff = item.AlphaText is null && item.BetaText is null
            ? null
            : DiffBuilder.Build(item.AlphaText, item.BetaText, ignore);

        return PartialView("_Diff", new DiffViewModel(item, diff));
    }

    private string? Secret(long id) =>
        connections.Find(id) is { } connection ? connections.Decrypt(connection) : null;

    private static string Label(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        return $"{builder.DataSource} / {builder.InitialCatalog}";
    }

    private IActionResult Error(string message) => BadRequest(new { error = message });
}
