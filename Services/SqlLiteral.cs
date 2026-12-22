using System.Globalization;
using Microsoft.Data.SqlClient;

namespace Panda.Services;

/// <summary>
/// One value as T-SQL text. The same text is used to compare, to store and to export,
/// so it must not depend on the culture of this computer.
/// </summary>
public static class SqlLiteral
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Name(string name) => $"[{name.Replace("]", "]]")}]";

    public static string Read(SqlDataReader reader, int i, string type)
    {
        if (reader.IsDBNull(i)) return "NULL";

        return type switch
        {
            // SqlDecimal holds all 38 digits; .NET decimal does not.
            "decimal" or "numeric" => reader.GetSqlDecimal(i).ToString(),
            "money" or "smallmoney" => reader.GetDecimal(i).ToString(Invariant),
            "bit" => reader.GetBoolean(i) ? "1" : "0",
            "float" => reader.GetDouble(i).ToString("R", Invariant),
            "real" => reader.GetFloat(i).ToString("R", Invariant),
            "date" => Date(reader.GetDateTime(i), "yyyy-MM-dd"),
            "smalldatetime" => Date(reader.GetDateTime(i), "yyyy-MM-dd'T'HH:mm:ss"),
            "datetime" => Date(reader.GetDateTime(i), "yyyy-MM-dd'T'HH:mm:ss.fff"),
            "datetime2" => Date(reader.GetDateTime(i), "yyyy-MM-dd'T'HH:mm:ss.fffffff"),
            "datetimeoffset" => $"'{reader.GetDateTimeOffset(i).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", Invariant)}'",
            "time" => $"'{reader.GetTimeSpan(i).ToString(@"hh\:mm\:ss\.fffffff", Invariant)}'",
            "uniqueidentifier" => $"'{reader.GetGuid(i)}'",
            "char" or "varchar" or "text" or "nchar" or "nvarchar" or "ntext" or "xml" or "sysname"
                => $"N'{reader.GetString(i).Replace("'", "''")}'",
            _ => reader.GetValue(i) is byte[] bytes
                ? "0x" + Convert.ToHexString(bytes)
                : Convert.ToString(reader.GetValue(i), Invariant)!
        };
    }

    /// <summary>A literal as people read it: text without the quotes.</summary>
    public static string Display(string literal)
    {
        var start = literal.StartsWith("N'") ? 2 : literal.StartsWith('\'') ? 1 : 0;
        return start == 0 ? literal : literal[start..^1].Replace("''", "'");
    }

    private static string Date(DateTime value, string format) => $"'{value.ToString(format, Invariant)}'";
}
