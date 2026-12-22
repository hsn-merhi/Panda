using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Panda.Services;

/// <summary>Turns a stored definition into a script that creates or updates the procedure.</summary>
public static class ProcedureScript
{
    public static string Build(ProcedureInfo procedure)
    {
        // The definition keeps its own line endings: they can be part of a text value.
        return string.Join("\n",
            $"SET ANSI_NULLS {OnOff(procedure.AnsiNulls)}",
            "GO",
            $"SET QUOTED_IDENTIFIER {OnOff(procedure.QuotedIdentifier)}",
            "GO",
            CreateOrAlter(procedure.Definition!.Trim(), procedure.SchemaName, procedure.ObjectName),
            "GO");
    }

    private static string OnOff(bool value) => value ? "ON" : "OFF";

    private static string CreateOrAlter(string definition, string schema, string name)
    {
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);

        var parsed = parser.Parse(new StringReader(definition), out var errors) as TSqlScript;
        var statement = errors.Count == 0
            ? parsed?.Batches.FirstOrDefault()?.Statements.FirstOrDefault() as ProcedureStatementBody
            : null;

        // The definition keeps its old name after a rename, and may leave out the schema.
        // Running it as it is would then create the wrong object.
        if (statement?.ProcedureReference?.Name is { } written && !Matches(written, schema, name))
        {
            definition = definition[..written.StartOffset]
                + $"{SqlLiteral.Name(schema)}.{SqlLiteral.Name(name)}"
                + definition[(written.StartOffset + written.FragmentLength)..];
        }

        // Comments may come first, so look for the CREATE keyword itself.
        var create = parser.GetTokenStream(new StringReader(definition), out _)
            .FirstOrDefault(token => token.TokenType == TSqlTokenType.Create);

        return create is null || statement is CreateOrAlterProcedureStatement
            ? definition
            : definition.Insert(create.Offset + create.Text.Length, " OR ALTER");
    }

    private static bool Matches(SchemaObjectName written, string schema, string name) =>
        written.BaseIdentifier.Value.Equals(name, StringComparison.OrdinalIgnoreCase)
        && (written.SchemaIdentifier?.Value ?? "dbo").Equals(schema, StringComparison.OrdinalIgnoreCase);
}
