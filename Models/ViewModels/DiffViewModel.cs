using DiffPlex.DiffBuilder.Model;

namespace Panda.Models.ViewModels;

public record DiffViewModel(ComparisonItem Item, SideBySideDiffModel? Diff);
