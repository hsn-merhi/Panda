using Microsoft.SqlServer.TransactSql.ScriptDom;
using Panda.Models;

namespace Panda.Services;

public static class ProcedureComparer
{
    public static ComparisonItem Compare(ProcedureInfo? alpha, ProcedureInfo? beta, bool ignoreWhitespaceComments)
    {
        var named = alpha ?? beta!;
        var item = new ComparisonItem
        {
            Kind = ItemKind.Procedure,
            SchemaName = named.SchemaName,
            ObjectName = named.ObjectName,
            AlphaText = Lines(alpha?.Definition),
            BetaText = Lines(beta?.Definition)
        };

        if (alpha is null) item.Status = ItemStatus.BetaOnly;
        else if (beta is null) item.Status = ItemStatus.AlphaOnly;
        else if (item.AlphaText is null || item.BetaText is null)
        {
            item.Status = ItemStatus.NotCompared;
            item.Note = alpha.Note ?? beta.Note;
        }
        else
        {
            item.Status = Same(item.AlphaText, item.BetaText, ignoreWhitespaceComments)
                ? ItemStatus.Identical
                : ItemStatus.Different;
        }

        return item;
    }

    // Line endings never count.
    private static string? Lines(string? text) => text?.ReplaceLineEndings("\n");

    private static bool Same(string alpha, string beta, bool ignoreWhitespaceComments)
    {
        if (alpha == beta) return true;
        if (!ignoreWhitespaceComments) return false;

        // If either side cannot be read as T-SQL, the text comparison above stands.
        return Tokens(alpha) is { } a && Tokens(beta) is { } b && a.SequenceEqual(b, StringComparer.Ordinal);
    }

    private static List<string>? Tokens(string sql)
    {
        var tokens = new TSql170Parser(initialQuotedIdentifiers: true)
            .GetTokenStream(new StringReader(sql), out var errors);
        if (errors.Count > 0) return null;

        return tokens
            .Where(token => token.TokenType is not (TSqlTokenType.WhiteSpace
                or TSqlTokenType.SingleLineComment
                or TSqlTokenType.MultilineComment
                or TSqlTokenType.EndOfFile))
            .Select(token => token.Text)
            .ToList();
    }
}
