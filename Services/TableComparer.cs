using Microsoft.SqlServer.Management.Smo;
using Panda.Models;

namespace Panda.Services;

public static class TableComparer
{
    public static ComparisonItem Compare(
        Table? alpha, Table? beta, TableScripter alphaScripter, TableScripter betaScripter)
    {
        var named = alpha ?? beta!;
        var item = new ComparisonItem
        {
            Kind = ItemKind.Table,
            SchemaName = named.Schema,
            ObjectName = named.Name
        };

        try
        {
            item.AlphaText = alpha is null ? null : alphaScripter.Script(alpha);
            item.BetaText = beta is null ? null : betaScripter.Script(beta);
        }
        // A lost connection ends the run; anything else only affects this table.
        catch (Exception error) when (alphaScripter.Connected && betaScripter.Connected)
        {
            item.Status = ItemStatus.NotCompared;
            item.Note = error.InnerException?.Message ?? error.Message;
            return item;
        }

        item.Status = alpha is null ? ItemStatus.BetaOnly
            : beta is null ? ItemStatus.AlphaOnly
            : item.AlphaText == item.BetaText ? ItemStatus.Identical
            : ItemStatus.Different;
        return item;
    }
}
