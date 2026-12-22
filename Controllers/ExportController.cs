using Microsoft.AspNetCore.Mvc;
using Panda.Models.ViewModels;
using Panda.Services;

namespace Panda.Controllers;

public class ExportController(
    ComparisonStore comparisons, ConnectionStore connections, ScriptExporter exporter) : Controller
{
    /// <summary>Reads the live database of the chosen side, never the saved result.</summary>
    [HttpPost]
    public async Task<IActionResult> Script([FromBody] ExportRequest request, CancellationToken cancel)
    {
        if (comparisons.Find(request.ComparisonId) is not { } comparison)
            return Error("This comparison no longer exists.");

        var beta = request.Source == "beta";
        var side = beta ? "Beta" : "Alpha";
        var id = beta ? comparison.BetaConnectionId : comparison.AlphaConnectionId;

        if (connections.Find(id) is not { } connection || connections.Decrypt(connection) is not { } secret)
            return Error($"The {side} connection of this comparison was removed or cannot be read.");

        var chosen = request.ItemIds.ToHashSet();
        var items = comparisons.Items(comparison.Id).Where(item => chosen.Contains(item.Id)).ToList();
        if (items.Count == 0) return Error("Tick something to export.");

        // Only used to warn about columns the other side lacks.
        var otherId = beta ? comparison.AlphaConnectionId : comparison.BetaConnectionId;
        var other = connections.Find(otherId) is { } twin ? connections.Decrypt(twin) : null;

        try
        {
            var label = beta ? comparison.BetaLabel : comparison.AlphaLabel;
            return Json(await exporter.ExportAsync(
                secret, other, items, request.Mode, $"{side} ({label})", cancel));
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            return Error(error.GetBaseException().Message);
        }
    }

    private IActionResult Error(string message) => BadRequest(new { error = message });
}
