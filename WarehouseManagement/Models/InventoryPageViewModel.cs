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
    public int WarningThresholdDays { get; init; } = ExpiryAlertOptions.DefaultWarningThresholdDays;
    public int UrgentThresholdDays { get; init; } = ExpiryAlertOptions.DefaultUrgentThresholdDays;
    public int ExpiredProductCount { get; init; }
    public int ExpiringProductCount { get; init; }
    public int ExpiredAlertCount { get; init; }
    public int ExpiringAlertCount { get; init; }
    public IReadOnlyList<ExpiryAlertItem> Alerts { get; init; } = [];
    public IReadOnlyList<ExpiryAlertItem> ExpiredAlerts => Alerts.Where(item => item.IsExpired).ToList();
    public IReadOnlyList<ExpiryAlertItem> ExpiringSoonAlerts => Alerts.Where(item => !item.IsExpired).ToList();
    public bool HasSoonBucket => WarningThresholdDays > UrgentThresholdDays;
    public InventoryFilterRequest InventoryFilter { get; init; } = new();
    public string? InventoryFilterError { get; init; }
    public IReadOnlyList<VInventoryStatus> Items { get; init; } = [];
    public IReadOnlyList<VStockMovementHistory> Movements { get; init; } = [];
    public int? SelectedMovementProductId { get; init; }
    public string? SelectedMovementProductLabel { get; init; }
    public bool CanViewFinancialMetrics { get; init; }
    public IReadOnlyList<CategoryInventorySummary> CategorySummaries { get; init; } = [];
    public IReadOnlyList<Category> FilterCategories { get; init; } = [];
    public IReadOnlyList<Product> FilterProducts { get; init; } = [];

    public int TotalProductCount => Items.Count;
    public long TotalQuantity => Items.Sum(item => (long)item.Quantity);
    public decimal TotalStockValue => Items.Sum(item => item.StockValue ?? item.Quantity * item.CostPrice);
}
