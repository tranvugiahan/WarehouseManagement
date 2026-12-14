using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class DashboardRepository(WarehouseDbContext context) : IDashboardStore
{
    public Task<List<VLowStockAlert>> GetLowStockAlertsAsync() =>
        context.VLowStockAlerts.AsNoTracking()
            .OrderBy(item => item.Quantity <= 0 ? 0 : 1)
            .ThenBy(item => item.Quantity - item.MinimumStock)
            .ThenBy(item => item.Quantity)
            .ThenBy(item => item.ProductName)
            .ThenBy(item => item.ProductId)
            .ToListAsync();

    public Task<List<VImportOrderTotal>> GetImportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive) =>
        context.VImportOrderTotals.AsNoTracking()
            .Where(o => o.ImportDate >= fromInclusive && o.ImportDate < toExclusive)
            .OrderByDescending(o => o.ImportDate)
            .ThenByDescending(o => o.Id)
            .ToListAsync();

    public Task<List<VExportOrderTotal>> GetExportOrdersInRangeAsync(
        DateOnly fromInclusive,
        DateOnly toExclusive,
        bool includeDamagedAndExpired)
    {
        var query = context.VExportOrderTotals.AsNoTracking()
            .Where(o => o.ExportDate >= fromInclusive && o.ExportDate < toExclusive);

        if (!includeDamagedAndExpired)
            query = query.Where(o => o.Type == "DELIVERY");

        return query
            .OrderByDescending(o => o.ExportDate)
            .ThenByDescending(o => o.Id)
            .ToListAsync();
    }

    public Task<List<VImportOrderTotal>> GetRecentImportOrdersAsync(int take) =>
        context.VImportOrderTotals.AsNoTracking()
            .OrderByDescending(o => o.ImportDate)
            .ThenByDescending(o => o.Id)
            .Take(take)
            .ToListAsync();

    public Task<List<VExportOrderTotal>> GetRecentExportOrdersAsync(int take, bool includeDamagedAndExpired)
    {
        var query = context.VExportOrderTotals.AsNoTracking();

        if (!includeDamagedAndExpired)
            query = query.Where(o => o.Type == "DELIVERY");

        return query
            .OrderByDescending(o => o.ExportDate)
            .ThenByDescending(o => o.Id)
            .Take(take)
            .ToListAsync();
    }

    public async Task<DashboardPendingApprovalCounts> GetPendingApprovalCountsAsync()
    {
        var pendingImports = await context.ImportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending);

        var pendingDeliveryExports = await context.ExportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending && o.Type == "DELIVERY");

        var pendingDamagedExports = await context.ExportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending && (o.Type == "DAMAGE" || o.Type == "EXPIRED"));

        var pendingStockTakes = await context.StockTakes.AsNoTracking()
            .CountAsync(st => st.Status == OrderStatus.Pending);

        return new DashboardPendingApprovalCounts(
            pendingImports,
            pendingDeliveryExports,
            pendingDamagedExports,
            pendingStockTakes);
    }

    public async Task<DashboardPersonalTaskCounts> GetPersonalTaskCountsAsync(int userId)
    {
        var myImports = await context.ImportOrders.AsNoTracking()
            .Where(o => o.CreatedBy == userId &&
                (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Pending || o.Status == OrderStatus.Rejected))
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        var myExports = await context.ExportOrders.AsNoTracking()
            .Where(o => o.CreatedBy == userId &&
                o.Type == "DELIVERY" &&
                (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Pending || o.Status == OrderStatus.Rejected))
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        var myStockTakes = await context.StockTakes.AsNoTracking()
            .Where(st => st.CreatedBy == userId &&
                (st.Status == OrderStatus.Draft || st.Status == OrderStatus.Pending || st.Status == OrderStatus.Rejected))
            .GroupBy(st => st.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        var importByStatus = myImports.ToDictionary(x => x.Status, x => x.Count, StringComparer.OrdinalIgnoreCase);
        var exportByStatus = myExports.ToDictionary(x => x.Status, x => x.Count, StringComparer.OrdinalIgnoreCase);
        var stockTakeByStatus = myStockTakes.ToDictionary(x => x.Status, x => x.Count, StringComparer.OrdinalIgnoreCase);

        return new DashboardPersonalTaskCounts(
            importByStatus.GetValueOrDefault(OrderStatus.Draft),
            importByStatus.GetValueOrDefault(OrderStatus.Pending),
            importByStatus.GetValueOrDefault(OrderStatus.Rejected),
            exportByStatus.GetValueOrDefault(OrderStatus.Draft),
            exportByStatus.GetValueOrDefault(OrderStatus.Pending),
            exportByStatus.GetValueOrDefault(OrderStatus.Rejected),
            stockTakeByStatus.GetValueOrDefault(OrderStatus.Draft),
            stockTakeByStatus.GetValueOrDefault(OrderStatus.Pending),
            stockTakeByStatus.GetValueOrDefault(OrderStatus.Rejected));
    }

    public async Task<DashboardAdminSystemStats> GetAdminSystemStatsAsync(
        DateTime todayStartGmt7,
        DateTime tomorrowStartGmt7)
    {
        var userGroups = await context.Users.AsNoTracking()
            .GroupBy(u => new { u.Role, u.Status })
            .Select(g => new { g.Key.Role, g.Key.Status, Count = g.Count() })
            .ToListAsync();

        var totalUsers = userGroups.Sum(g => g.Count);
        var activeUsers = userGroups
            .Where(g => string.Equals(g.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            .Sum(g => g.Count);
        var inactiveUsers = totalUsers - activeUsers;
        var adminCount = userGroups
            .Where(g => string.Equals(g.Role, "ADMIN", StringComparison.OrdinalIgnoreCase))
            .Sum(g => g.Count);
        var managerCount = userGroups
            .Where(g => string.Equals(g.Role, "MANAGER", StringComparison.OrdinalIgnoreCase))
            .Sum(g => g.Count);
        var employeeCount = userGroups
            .Where(g => string.Equals(g.Role, "EMPLOYEE", StringComparison.OrdinalIgnoreCase))
            .Sum(g => g.Count);

        var sevenDaysStartGmt7 = todayStartGmt7.AddDays(-6);
        var auditToday = await context.AuditLogs.AsNoTracking()
            .CountAsync(log => log.CreatedAt >= todayStartGmt7 && log.CreatedAt < tomorrowStartGmt7);
        var auditLast7Days = await context.AuditLogs.AsNoTracking()
            .CountAsync(log => log.CreatedAt >= sevenDaysStartGmt7 && log.CreatedAt < tomorrowStartGmt7);

        return new DashboardAdminSystemStats(
            totalUsers,
            activeUsers,
            inactiveUsers,
            adminCount,
            managerCount,
            employeeCount,
            auditToday,
            auditLast7Days);
    }
}
