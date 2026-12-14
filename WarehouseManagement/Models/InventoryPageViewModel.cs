using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public enum LowStockAlertLevel
{
    OutOfStock,
    BelowMinimum,
    AtMinimum
}

public sealed record LowStockAlertItem(
    int ProductId,
    string Sku,
    string ProductName,
    string CategoryName,
    string UnitName,
    int Quantity,
    int MinimumStock,
    LowStockAlertLevel Level)
{
    public bool IsOutOfStock => Level == LowStockAlertLevel.OutOfStock;
    public bool IsBelowMinimum => Level == LowStockAlertLevel.BelowMinimum;
    public bool IsAtMinimum => Level == LowStockAlertLevel.AtMinimum;
    public int ShortageQuantity => Math.Max(0, MinimumStock - Quantity);
}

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
    public int ExpiryAlertProductCount { get; init; }
    public int ExpiredAlertCount { get; init; }
    public int ExpiringAlertCount { get; init; }
    public IReadOnlyList<ExpiryAlertItem> Alerts { get; init; } = [];
    public IReadOnlyList<ExpiryAlertItem> ExpiredAlerts => Alerts.Where(item => item.IsExpired).ToList();
    public IReadOnlyList<ExpiryAlertItem> ExpiringSoonAlerts => Alerts.Where(item => !item.IsExpired).ToList();
    public bool HasSoonBucket => WarningThresholdDays > UrgentThresholdDays;
    public IReadOnlyList<LowStockAlertItem> LowStockAlerts { get; init; } = [];
    public string LowStockLevelFilter { get; init; } = "all";
    public int? LowStockSummaryCount { get; init; }
    public int? OutOfStockSummaryCount { get; init; }
    public int? BelowMinimumSummaryCount { get; init; }
    public int? AtMinimumSummaryCount { get; init; }
    public int LowStockAlertCount => LowStockSummaryCount ?? LowStockAlerts.Count;
    public int OutOfStockAlertCount => OutOfStockSummaryCount ?? LowStockAlerts.Count(item => item.IsOutOfStock);
    public int BelowMinimumAlertCount => BelowMinimumSummaryCount ?? LowStockAlerts.Count(item => item.IsBelowMinimum);
    public int AtMinimumAlertCount => AtMinimumSummaryCount ?? LowStockAlerts.Count(item => item.IsAtMinimum);
    public InventoryFilterRequest InventoryFilter { get; init; } = new();
    public string? InventoryFilterError { get; set; }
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
