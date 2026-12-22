using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace Panda.Services;

public static class DiffBuilder
{
    public static SideBySideDiffModel Build(string? alpha, string? beta, bool ignoreWhitespace) =>
        SideBySideDiffBuilder.Diff(alpha ?? "", beta ?? "", ignoreWhiteSpace: ignoreWhitespace);
}
