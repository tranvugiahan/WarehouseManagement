using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public sealed record CategoryInventorySummary(
    int CategoryId,
    string CategoryName,
    int ProductCount,
    long TotalQuantity,
    decimal TotalStockValue);

public sealed class InventoryPageViewModel
{
    public string Filter { get; init; } = "all";
    public IReadOnlyList<ExpiryAlertItem> Alerts { get; init; } = [];
    public InventoryFilterRequest InventoryFilter { get; init; } = new();
    public string? InventoryFilterError { get; init; }
    public IReadOnlyList<VInventoryStatus> Items { get; init; } = [];
    public IReadOnlyList<VStockMovementHistory> Movements { get; init; } = [];
    public int? SelectedMovementProductId { get; init; }
    public IReadOnlyList<CategoryInventorySummary> CategorySummaries { get; init; } = [];
    public IReadOnlyList<Category> FilterCategories { get; init; } = [];
    public IReadOnlyList<Product> FilterProducts { get; init; } = [];

    public int TotalProductCount => Items.Count;
    public long TotalQuantity => Items.Sum(item => (long)item.Quantity);
    public decimal TotalStockValue => Items.Sum(item => item.StockValue ?? item.Quantity * item.CostPrice);
}
