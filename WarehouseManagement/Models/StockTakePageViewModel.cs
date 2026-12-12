namespace WarehouseManagement.Models;

public sealed class StockTakeLineViewModel
{
    public int ProductId { get; init; }
    public string Sku { get; init; } = "";
    public string ProductName { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public int SystemQuantity { get; init; }
    public int? ActualQuantity { get; set; }
    public int? Difference => ActualQuantity.HasValue ? ActualQuantity.Value - SystemQuantity : null;
}
public sealed class StockTakePageViewModel
{
    public IReadOnlyList<StockTake> StockTakes { get; init; } = [];
    public IReadOnlyList<Category> Categories { get; init; } = [];
    public StockTake? Selected { get; init; }
    public string? Error { get; init; }
    public List<StockTakeLineViewModel> Lines { get; init; } = [];
}
public sealed class CreateStockTakeRequest { public int? CategoryId { get; set; } }
public sealed class UpdateStockTakeRequest
{
    public int StockTakeId { get; set; }
    public Dictionary<int, int?> ActualQuantities { get; set; } = [];
}
