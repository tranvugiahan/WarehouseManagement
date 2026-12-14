using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public enum DashboardRole
{
    Admin,
    Manager,
    Employee
}

public sealed record DashboardInventoryMetrics(
    int TotalProductCount,
    int ActiveProductCount,
    int InStockProductCount,
    long TotalQuantity,
    decimal? TotalStockValue);

public sealed record DashboardCategoryStockItem(
    int CategoryId,
    string CategoryName,
    int ProductCount,
    long TotalQuantity,
    decimal? TotalStockValue);

public sealed record DashboardFlowMetrics(
    int MonthApprovedOrderCount,
    long MonthApprovedQuantity,
    decimal? MonthApprovedAmount,
    int TodayApprovedOrderCount,
    long TodayApprovedQuantity,
    decimal? TodayApprovedAmount);

public sealed record DashboardDamagedExportMetrics(
    int MonthApprovedOrderCount,
    int DamageOrderCount,
    int ExpiredOrderCount,
    long MonthApprovedQuantity,
    decimal MonthApprovedAmount);

public sealed record DashboardOrderActivityItem(
    int OrderId,
    string Code,
    string Direction,
    string DirectionLabel,
    string PartnerOrDestination,
    DateOnly OrderDate,
    int TotalQuantity,
    decimal? TotalAmount,
    string Status,
    string StatusLabel,
    string TargetController,
    string TargetAction);

public sealed record DashboardLowStockAlertItem(
    int ProductId,
    string Sku,
    string ProductName,
    string CategoryName,
    string UnitName,
    int Quantity,
    int MinimumStock)
{
    public bool IsOutOfStock => Quantity <= 0;
    public int ShortageQuantity => Math.Max(0, MinimumStock - Quantity);
}

public sealed record DashboardPendingApprovalCounts(
    int PendingImportCount,
    int PendingDeliveryExportCount,
    int PendingDamagedExportCount,
    int PendingStockTakeCount)
{
    public int TotalPendingCount =>
        PendingImportCount + PendingDeliveryExportCount + PendingDamagedExportCount + PendingStockTakeCount;
}

public sealed record DashboardPersonalTaskCounts(
    int MyDraftImportCount,
    int MyPendingImportCount,
    int MyRejectedImportCount,
    int MyDraftDeliveryExportCount,
    int MyPendingDeliveryExportCount,
    int MyRejectedDeliveryExportCount,
    int MyDraftStockTakeCount,
    int MyPendingStockTakeCount = 0,
    int MyRejectedStockTakeCount = 0)
{
    public int ActiveDraftStockTakeCount => MyDraftStockTakeCount;
    public int TotalDraftCount => MyDraftImportCount + MyDraftDeliveryExportCount + MyDraftStockTakeCount;
    public int TotalPendingCount => MyPendingImportCount + MyPendingDeliveryExportCount + MyPendingStockTakeCount;
    public int TotalRejectedCount => MyRejectedImportCount + MyRejectedDeliveryExportCount + MyRejectedStockTakeCount;
    public int TotalActionNeededCount => TotalDraftCount + TotalRejectedCount;
}

public sealed record DashboardAdminSystemStats(
    int TotalUserCount,
    int ActiveUserCount,
    int InactiveUserCount,
    int AdminCount,
    int ManagerCount,
    int EmployeeCount,
    int AuditLogsTodayCount,
    int AuditLogsLast7DaysCount);

public sealed class DashboardViewModel
{
    public DashboardRole Role { get; init; }
    public string RoleCode { get; init; } = string.Empty;
    public string RoleDisplayName { get; init; } = string.Empty;
    public string CurrentUserName { get; init; } = string.Empty;

    public DateTime GeneratedAtGmt7 { get; init; }
    public DateOnly TodayGmt7 { get; init; }
    public DateOnly MonthStartGmt7 { get; init; }

    public bool CanViewFinancialMetrics { get; init; }
    public bool CanViewDamagedExports { get; init; }
    public bool CanApproveOrders { get; init; }
    public bool CanViewAdminOverview { get; init; }

    public DashboardInventoryMetrics Inventory { get; init; } = new(0, 0, 0, 0, null);
    public DashboardFlowMetrics ImportOverview { get; init; } = new(0, 0, null, 0, 0, null);
    public DashboardFlowMetrics DeliveryExportOverview { get; init; } = new(0, 0, null, 0, 0, null);
    public DashboardDamagedExportMetrics? DamagedExportOverview { get; init; }

    public int TotalMonthExportOrderCount =>
        DeliveryExportOverview.MonthApprovedOrderCount + (DamagedExportOverview?.MonthApprovedOrderCount ?? 0);

    public long TotalMonthExportQuantity =>
        DeliveryExportOverview.MonthApprovedQuantity + (DamagedExportOverview?.MonthApprovedQuantity ?? 0);

    public decimal? TotalMonthExportAmount => CanViewFinancialMetrics
        ? (DeliveryExportOverview.MonthApprovedAmount ?? 0m) + (DamagedExportOverview?.MonthApprovedAmount ?? 0m)
        : null;

    public int TotalLowStockCount { get; init; }
    public int OutOfStockCount { get; init; }
    public int LowStockOnlyCount { get; init; }
    public IReadOnlyList<DashboardLowStockAlertItem> LowStockAlerts { get; init; } = [];

    public int WarningThresholdDays { get; init; } = ExpiryAlertOptions.DefaultWarningThresholdDays;
    public int UrgentThresholdDays { get; init; } = ExpiryAlertOptions.DefaultUrgentThresholdDays;
    public int ExpiredProductCount { get; init; }
    public int ExpiringProductCount { get; init; }
    public int ExpiredLineCount { get; init; }
    public int UrgentExpiringLineCount { get; init; }
    public int SoonExpiringLineCount { get; init; }
    public int ExpiringLineCount => UrgentExpiringLineCount + SoonExpiringLineCount;
    public int TotalExpiryAlertLineCount => ExpiredLineCount + UrgentExpiringLineCount + SoonExpiringLineCount;
    public IReadOnlyList<ExpiryAlertItem> ExpiryAlerts { get; init; } = [];

    public IReadOnlyList<DashboardCategoryStockItem> CategorySummaries { get; init; } = [];
    public IReadOnlyList<DashboardOrderActivityItem> RecentActivities { get; init; } = [];

    public DashboardPendingApprovalCounts? PendingApprovals { get; init; }
    public DashboardPersonalTaskCounts? PersonalTasks { get; init; }
    public DashboardAdminSystemStats? AdminOverview { get; init; }
}
