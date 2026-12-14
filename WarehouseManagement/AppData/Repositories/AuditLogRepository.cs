using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class AuditLogRepository(WarehouseDbContext db) : IAuditLogStore
{
    public async Task<AuditLogQueryPage> QueryAsync(AuditLogFilterRequest filter)
    {
        var query = AuditLogPolicy.ApplyFilter(
            db.AuditLogs.AsNoTracking().Include(log => log.User),
            filter);

        var totalCount = await query.CountAsync();
        var pageSize = filter.PageSize;
        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)pageSize);
        var effectivePage = Math.Clamp(filter.Page, 1, totalPages);

        var items = totalCount == 0
            ? []
            : await query
                .OrderByDescending(log => log.CreatedAt)
                .ThenByDescending(log => log.Id)
                .Skip((effectivePage - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

        return new AuditLogQueryPage(items, totalCount, effectivePage, pageSize);
    }

    public async Task<AuditLogExportBatch> QueryAllForExportAsync(AuditLogFilterRequest filter, int maxRows = AuditLogService.DefaultExportMaxRows)
    {
        var effectiveLimit = Math.Clamp(maxRows, 1, 20000);
        var query = AuditLogPolicy.ApplyFilter(
            db.AuditLogs.AsNoTracking().Include(log => log.User),
            filter);

        var totalMatchingCount = await query.CountAsync();
        var items = totalMatchingCount == 0
            ? []
            : await query
                .OrderByDescending(log => log.CreatedAt)
                .ThenByDescending(log => log.Id)
                .Take(effectiveLimit)
                .ToListAsync();

        return new AuditLogExportBatch(items, totalMatchingCount, effectiveLimit);
    }

    public async Task<IReadOnlyList<AuditLogUserOption>> GetFilterUsersAsync() =>
        await db.Users.AsNoTracking()
            .OrderBy(user => user.Status != "ACTIVE")
            .ThenBy(user => user.FullName)
            .ThenBy(user => user.Id)
            .Select(user => new AuditLogUserOption(user.Id, user.FullName, user.Username, user.Role, user.Status))
            .ToListAsync();

    public async Task<IReadOnlyList<string>> GetDistinctModulesAsync() =>
        await db.AuditLogs.AsNoTracking()
            .Select(log => log.Module)
            .Distinct()
            .ToListAsync();

    public async Task<IReadOnlyDictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo>> ResolveReferencesAsync(
        IReadOnlyList<AuditLog> logs)
    {
        var result = new Dictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo>();
        if (logs.Count == 0)
            return result;

        var importIds = CollectIntIds(logs, "IMPORT");
        if (importIds.Length > 0)
        {
            var imports = await db.ImportOrders.AsNoTracking()
                .Where(order => importIds.Contains(order.Id))
                .Select(order => new { order.Id, order.Code })
                .ToListAsync();
            foreach (var order in imports)
            {
                result[("IMPORT", order.Id)] = new AuditLogReferenceInfo(
                    $"Phiếu nhập {order.Code} (#{order.Id})",
                    $"/ImportOrder/StatusHistory/{order.Id}");
            }
        }

        var exportIds = CollectIntIds(logs, "EXPORT");
        if (exportIds.Length > 0)
        {
            var exports = await db.ExportOrders.AsNoTracking()
                .Where(order => exportIds.Contains(order.Id))
                .Select(order => new { order.Id, order.Code, order.Type })
                .ToListAsync();
            foreach (var order in exports)
            {
                var typeLabel = order.Type switch
                {
                    "DAMAGE" => "Phiếu xuất hư hỏng",
                    "EXPIRED" => "Phiếu xuất hết hạn",
                    _ => "Phiếu xuất"
                };
                result[("EXPORT", order.Id)] = new AuditLogReferenceInfo(
                    $"{typeLabel} {order.Code} (#{order.Id})",
                    $"/ExportOrder/StatusHistory/{order.Id}");
            }
        }

        var stockTakeIds = CollectIntIds(logs, "STOCKTAKE");
        if (stockTakeIds.Length > 0)
        {
            var stockTakes = await db.StockTakes.AsNoTracking()
                .Where(st => stockTakeIds.Contains(st.Id))
                .Select(st => new { st.Id, st.Code })
                .ToListAsync();
            foreach (var st in stockTakes)
            {
                result[("STOCKTAKE", st.Id)] = new AuditLogReferenceInfo(
                    $"Phiếu kiểm kê {st.Code} (#{st.Id})",
                    $"/StockTake/Index/{st.Id}");
            }
        }

        var userIds = CollectIntIds(logs, "USER");
        if (userIds.Length > 0)
        {
            var users = await db.Users.AsNoTracking()
                .Where(user => userIds.Contains(user.Id))
                .Select(user => new { user.Id, user.FullName, user.Username })
                .ToListAsync();
            foreach (var user in users)
            {
                result[("USER", user.Id)] = new AuditLogReferenceInfo(
                    $"Tài khoản {user.FullName} ({user.Username})",
                    null);
            }
        }

        return result;
    }

    private static int[] CollectIntIds(IReadOnlyList<AuditLog> logs, string canonicalModule) =>
        logs.Where(log =>
                log.ReferenceId.HasValue &&
                log.ReferenceId.Value is > 0 and <= int.MaxValue &&
                AuditLogPolicy.NormalizeModuleKey(log.Module) == canonicalModule)
            .Select(log => (int)log.ReferenceId!.Value)
            .Distinct()
            .ToArray();
}
