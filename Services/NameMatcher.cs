namespace Panda.Services;

public static class NameMatcher
{
    /// <summary>
    /// Pairs objects by schema and name, ignoring case. An exact match wins first,
    /// so case-sensitive databases with two names that differ only by case still work.
    /// </summary>
    public static List<(T? Alpha, T? Beta)> Pair<T>(
        IEnumerable<T> alpha, IEnumerable<T> beta, Func<T, (string Schema, string Name)> key) where T : class
    {
        var remaining = beta.ToList();
        var exact = remaining.ToDictionary(key);
        var pairs = new List<(T? Alpha, T? Beta)>();
        var unmatched = new List<T>();

        foreach (var item in alpha)
        {
            if (exact.Remove(key(item), out var match)) pairs.Add((item, match));
            else unmatched.Add(item);
        }

        var loose = remaining.Where(item => exact.ContainsKey(key(item)))
            .ToLookup(item => Lower(key(item)));
        var used = new HashSet<T>();

        foreach (var item in unmatched)
        {
            var match = loose[Lower(key(item))].FirstOrDefault(candidate => !used.Contains(candidate));
            if (match is not null) used.Add(match);
            pairs.Add((item, match));
        }

        pairs.AddRange(remaining
            .Where(item => exact.ContainsKey(key(item)) && !used.Contains(item))
            .Select(item => ((T?)null, (T?)item)));

        return pairs
            .OrderBy(pair => key(pair.Alpha ?? pair.Beta!).Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => key(pair.Alpha ?? pair.Beta!).Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static (string, string) Lower((string Schema, string Name) key) =>
        (key.Schema.ToUpperInvariant(), key.Name.ToUpperInvariant());
}
