namespace Panda.Models.ViewModels;

public record RowsViewModel(ComparisonItem Item, List<RowDiff> Rows, ItemStatus? Filter, int Page, int Pages);
