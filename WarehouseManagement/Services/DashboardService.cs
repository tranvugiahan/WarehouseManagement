using System.Security.Claims;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public enum DashboardResult
{
    Ok,
    Forbidden
}

public interface IDashboardStore
{
    Task<List<VLowStockAlert>> GetLowStockAlertsAsync();
    Task<List<VImportOrderTotal>> GetImportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive);
    Task<List<VExportOrderTotal>> GetExportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive, bool includeDamagedAndExpired);
    Task<List<VImportOrderTotal>> GetRecentImportOrdersAsync(int take);
    Task<List<VExportOrderTotal>> GetRecentExportOrdersAsync(int take, bool includeDamagedAndExpired);
    Task<DashboardPendingApprovalCounts> GetPendingApprovalCountsAsync();
    Task<DashboardPersonalTaskCounts> GetPersonalTaskCountsAsync(int userId);
    Task<DashboardAdminSystemStats> GetAdminSystemStatsAsync(DateTime todayStartGmt7, DateTime tomorrowStartGmt7);
}

public sealed class DashboardService(
    IDashboardStore store,
    InventoryService inventory,
    ExpiryAlertService expiryAlerts)
{
    public async Task<(DashboardResult Result, DashboardViewModel? Model)> BuildDashboardAsync(
        ClaimsPrincipal? user,
        DateTimeOffset? utcNow = null)
    {
        if (!DashboardPolicy.TryResolveActor(user, out var userId, out var role))
            return (DashboardResult.Forbidden, null);

        var effectiveUtcNow = utcNow ?? DateTimeOffset.UtcNow;
        var generatedAtGmt7 = DashboardPolicy.ToGmt7(effectiveUtcNow);
        var todayGmt7 = DateOnly.FromDateTime(generatedAtGmt7);
        var (monthStartGmt7, nextMonthStartGmt7) = DashboardPolicy.GetMonthRangeGmt7(todayGmt7);
        var (todayStartGmt7, tomorrowStartGmt7) = DashboardPolicy.GetDayBoundsGmt7(todayGmt7);

        var canViewFinancial = DashboardPolicy.CanViewFinancialMetrics(role);
        var canViewDamaged = DashboardPolicy.CanViewDamagedExports(role);
        var canApprove = DashboardPolicy.CanApproveOrders(role);
        var canViewAdmin = DashboardPolicy.CanViewAdminOverview(role);

        var inventorySnapshot = await inventory.GetInventoryAsync();
        var inventoryMetrics = BuildInventoryMetrics(inventorySnapshot.Items, canViewFinancial);
        var categorySummaries = BuildCategorySummaries(inventorySnapshot.CategorySummaries, canViewFinancial);

        var lowStockRows = await store.GetLowStockAlertsAsync();
        var (totalLowStock, outOfStockCount, lowStockOnlyCount, lowStockPreview) = BuildLowStockAlerts(lowStockRows);

        var expirySummary = await expiryAlerts.GetSummaryForWindowAsync(30, 7);
        var expiredLineCount = expirySummary.Alerts.Count(a => a.Status == ExpiryAlertStatus.Expired);
        var urgentExpiringLineCount = expirySummary.Alerts.Count(a => a.Status is ExpiryAlertStatus.Today or ExpiryAlertStatus.Urgent);
        var soonExpiringLineCount = expirySummary.Alerts.Count(a => a.Status == ExpiryAlertStatus.Soon);

        var monthImports = await store.GetImportOrdersInRangeAsync(monthStartGmt7, nextMonthStartGmt7);
        var importOverview = BuildImportOverview(monthImports, monthStartGmt7, nextMonthStartGmt7, todayGmt7, canViewFinancial);

        var monthExports = await store.GetExportOrdersInRangeAsync(monthStartGmt7, nextMonthStartGmt7, canViewDamaged);
        var (deliveryExportOverview, damagedExportOverview) = BuildExportOverview(
            monthExports, monthStartGmt7, nextMonthStartGmt7, todayGmt7, canViewFinancial, canViewDamaged);

        var recentImports = await store.GetRecentImportOrdersAsync(DashboardPolicy.RecentActivityPreviewLimit);
        var recentExports = await store.GetRecentExportOrdersAsync(DashboardPolicy.RecentActivityPreviewLimit, canViewDamaged);
        var recentActivities = BuildRecentActivities(recentImports, recentExports, canViewFinancial, canViewDamaged);

        DashboardPendingApprovalCounts? pendingApprovals = canApprove
            ? await store.GetPendingApprovalCountsAsync()
            : null;

        DashboardPersonalTaskCounts? personalTasks = !canApprove
            ? await store.GetPersonalTaskCountsAsync(userId)
            : null;

        DashboardAdminSystemStats? adminOverview = canViewAdmin
            ? await store.GetAdminSystemStatsAsync(todayStartGmt7, tomorrowStartGmt7)
            : null;

        var model = new DashboardViewModel
        {
            Role = role,
            RoleCode = DashboardPolicy.GetRoleCode(role),
            RoleDisplayName = DashboardPolicy.GetRoleDisplayName(role),
            CurrentUserName = user?.Identity?.Name ?? string.Empty,
            GeneratedAtGmt7 = generatedAtGmt7,
            TodayGmt7 = todayGmt7,
            MonthStartGmt7 = monthStartGmt7,
            CanViewFinancialMetrics = canViewFinancial,
            CanViewDamagedExports = canViewDamaged,
            CanApproveOrders = canApprove,
            CanViewAdminOverview = canViewAdmin,
            Inventory = inventoryMetrics,
            ImportOverview = importOverview,
            DeliveryExportOverview = deliveryExportOverview,
            DamagedExportOverview = damagedExportOverview,
            TotalLowStockCount = totalLowStock,
            OutOfStockCount = outOfStockCount,
            LowStockOnlyCount = lowStockOnlyCount,
            LowStockAlerts = lowStockPreview,
            WarningThresholdDays = expirySummary.WarningThresholdDays,
            UrgentThresholdDays = expirySummary.UrgentThresholdDays,
            ExpiredProductCount = expirySummary.ExpiredProductCount,
            ExpiringProductCount = expirySummary.ExpiringProductCount,
            ExpiredLineCount = expiredLineCount,
            UrgentExpiringLineCount = urgentExpiringLineCount,
            SoonExpiringLineCount = soonExpiringLineCount,
            ExpiryAlerts = expirySummary.Alerts.Take(DashboardPolicy.ExpiryAlertPreviewLimit).ToList(),
            CategorySummaries = categorySummaries,
            RecentActivities = recentActivities,
            PendingApprovals = pendingApprovals,
            PersonalTasks = personalTasks,
            AdminOverview = adminOverview
        };

        return (DashboardResult.Ok, model);
    }

    private static DashboardInventoryMetrics BuildInventoryMetrics(
        IReadOnlyList<VInventoryStatus> items,
        bool canViewFinancial)
    {
        var totalProducts = items.Count;
        var activeProducts = items.Count(item => string.Equals(item.ProductStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase));
        var inStockProducts = items.Count(item => item.Quantity > 0);
        var totalQuantity = items.Sum(item => (long)item.Quantity);
        decimal? totalStockValue = canViewFinancial
            ? items.Sum(item => item.StockValue ?? item.Quantity * item.CostPrice)
            : null;

        return new DashboardInventoryMetrics(
            totalProducts,
            activeProducts,
            inStockProducts,
            totalQuantity,
            totalStockValue);
    }

    private static IReadOnlyList<DashboardCategoryStockItem> BuildCategorySummaries(
        IReadOnlyList<CategoryInventorySummary> summaries,
        bool canViewFinancial)
    {
        var ordered = canViewFinancial
            ? summaries
                .OrderByDescending(c => c.TotalStockValue)
                .ThenByDescending(c => c.TotalQuantity)
                .ThenBy(c => c.CategoryName, StringComparer.CurrentCultureIgnoreCase)
            : summaries
                .OrderByDescending(c => c.TotalQuantity)
                .ThenByDescending(c => c.ProductCount)
                .ThenBy(c => c.CategoryName, StringComparer.CurrentCultureIgnoreCase);

        return ordered
            .Take(DashboardPolicy.CategorySummaryLimit)
            .Select(c => new DashboardCategoryStockItem(
                c.CategoryId,
                c.CategoryName,
                c.ProductCount,
                c.TotalQuantity,
                canViewFinancial ? c.TotalStockValue : null))
            .ToList();
    }

    private static (int Total, int OutOfStock, int LowStockOnly, IReadOnlyList<DashboardLowStockAlertItem> Preview)
        BuildLowStockAlerts(IEnumerable<VLowStockAlert> rows)
    {
        var eligible = rows
            .Where(item =>
                string.Equals(item.ProductStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
                item.Quantity <= item.MinimumStock)
            .OrderBy(item => item.Quantity <= 0 ? 0 : 1)
            .ThenBy(item => item.Quantity - item.MinimumStock)
            .ThenBy(item => item.Quantity)
            .ThenBy(item => item.ProductName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.ProductId)
            .ToList();

        var outOfStock = eligible.Count(item => item.Quantity <= 0);
        var lowStockOnly = eligible.Count - outOfStock;

        var preview = eligible
            .Take(DashboardPolicy.LowStockPreviewLimit)
            .Select(item => new DashboardLowStockAlertItem(
                item.ProductId,
                item.Sku,
                item.ProductName,
                item.CategoryName,
                item.UnitName,
                item.Quantity,
                item.MinimumStock))
            .ToList();

        return (eligible.Count, outOfStock, lowStockOnly, preview);
    }

    private static DashboardFlowMetrics BuildImportOverview(
        IEnumerable<VImportOrderTotal> orders,
        DateOnly monthStart,
        DateOnly nextMonthStart,
        DateOnly todayGmt7,
        bool canViewFinancial)
    {
        var approvedInMonth = orders
            .Where(o =>
                string.Equals(o.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase) &&
                o.ImportDate >= monthStart &&
                o.ImportDate < nextMonthStart)
            .ToList();

        var approvedToday = approvedInMonth
            .Where(o => o.ImportDate == todayGmt7)
            .ToList();

        return new DashboardFlowMetrics(
            approvedInMonth.Count,
            approvedInMonth.Sum(o => (long)o.TotalQuantity),
            canViewFinancial ? approvedInMonth.Sum(o => o.TotalAmount) : null,
            approvedToday.Count,
            approvedToday.Sum(o => (long)o.TotalQuantity),
            canViewFinancial ? approvedToday.Sum(o => o.TotalAmount) : null);
    }

    private static (DashboardFlowMetrics Delivery, DashboardDamagedExportMetrics? Damaged) BuildExportOverview(
        IEnumerable<VExportOrderTotal> orders,
        DateOnly monthStart,
        DateOnly nextMonthStart,
        DateOnly todayGmt7,
        bool canViewFinancial,
        bool canViewDamaged)
    {
        var approvedInMonth = orders
            .Where(o =>
                string.Equals(o.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase) &&
                o.ExportDate >= monthStart &&
                o.ExportDate < nextMonthStart)
            .ToList();

        var deliveryInMonth = approvedInMonth
            .Where(o => DashboardPolicy.IsDeliveryExport(o.Type))
            .ToList();

        var deliveryToday = deliveryInMonth
            .Where(o => o.ExportDate == todayGmt7)
            .ToList();

        var deliveryMetrics = new DashboardFlowMetrics(
            deliveryInMonth.Count,
            deliveryInMonth.Sum(o => (long)o.TotalQuantity),
            canViewFinancial ? deliveryInMonth.Sum(o => o.TotalAmount) : null,
            deliveryToday.Count,
            deliveryToday.Sum(o => (long)o.TotalQuantity),
            canViewFinancial ? deliveryToday.Sum(o => o.TotalAmount) : null);

        if (!canViewDamaged)
            return (deliveryMetrics, null);

        var damagedInMonth = approvedInMonth
            .Where(o => DashboardPolicy.IsDamagedOrExpiredExport(o.Type))
            .ToList();

        var damageCount = damagedInMonth.Count(o => string.Equals(o.Type?.Trim(), "DAMAGE", StringComparison.OrdinalIgnoreCase));
        var expiredCount = damagedInMonth.Count(o => string.Equals(o.Type?.Trim(), "EXPIRED", StringComparison.OrdinalIgnoreCase));

        var damagedMetrics = new DashboardDamagedExportMetrics(
            damagedInMonth.Count,
            damageCount,
            expiredCount,
            damagedInMonth.Sum(o => (long)o.TotalQuantity),
            damagedInMonth.Sum(o => o.TotalAmount));

        return (deliveryMetrics, damagedMetrics);
    }

    private static IReadOnlyList<DashboardOrderActivityItem> BuildRecentActivities(
        IEnumerable<VImportOrderTotal> recentImports,
        IEnumerable<VExportOrderTotal> recentExports,
        bool canViewFinancial,
        bool canViewDamaged)
    {
        var activities = new List<DashboardOrderActivityItem>();

        foreach (var importOrder in recentImports)
        {
            var normalizedStatus = importOrder.Status?.Trim().ToUpperInvariant() ?? string.Empty;
            activities.Add(new DashboardOrderActivityItem(
                importOrder.Id,
                importOrder.Code,
                "IMPORT",
                "Nhập kho",
                string.IsNullOrWhiteSpace(importOrder.SupplierName) ? "—" : importOrder.SupplierName,
                importOrder.ImportDate,
                importOrder.TotalQuantity,
                canViewFinancial ? importOrder.TotalAmount : null,
                normalizedStatus,
                OrderStatus.DisplayName(normalizedStatus),
                "ImportOrder",
                "Index"));
        }

        foreach (var exportOrder in recentExports)
        {
            if (!canViewDamaged && !DashboardPolicy.IsDeliveryExport(exportOrder.Type))
                continue;

            var normalizedStatus = exportOrder.Status?.Trim().ToUpperInvariant() ?? string.Empty;
            var (direction, label, action) = DashboardPolicy.GetExportDirectionMeta(exportOrder.Type);
            var partner = !string.IsNullOrWhiteSpace(exportOrder.Destination)
                ? exportOrder.Destination
                : direction == "EXPORT_DELIVERY"
                    ? "—"
                    : label;

            activities.Add(new DashboardOrderActivityItem(
                exportOrder.Id,
                exportOrder.Code,
                direction,
                label,
                partner,
                exportOrder.ExportDate,
                exportOrder.TotalQuantity,
                canViewFinancial ? exportOrder.TotalAmount : null,
                normalizedStatus,
                OrderStatus.DisplayName(normalizedStatus),
                "ExportOrder",
                action));
        }

        return activities
            .OrderByDescending(a => a.OrderDate)
            .ThenByDescending(a => a.OrderId)
            .ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .Take(DashboardPolicy.RecentActivityPreviewLimit)
            .ToList();
    }
}
