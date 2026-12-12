using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class NotificationRepository(WarehouseDbContext context) : INotificationStore
{
    public Task<List<VLowStockAlert>> GetLowStockAlertsAsync(CancellationToken cancellationToken = default)
    {
        if (context.Database.IsRelational())
        {
            return context.VLowStockAlerts.AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        return (
            from inventory in context.Inventories.AsNoTracking()
            join product in context.Products.AsNoTracking() on inventory.ProductId equals product.Id
            where product.Status == "ACTIVE" && inventory.Quantity <= product.MinimumStock
            select new VLowStockAlert
            {
                ProductId = product.Id,
                Sku = product.Sku,
                Barcode = product.Barcode,
                ProductName = product.Name,
                CategoryId = product.CategoryId,
                CategoryName = string.Empty,
                UnitName = string.Empty,
                ProductStatus = product.Status,
                Quantity = inventory.Quantity,
                MinimumStock = product.MinimumStock,
                IsLowStock = true,
                CostPrice = product.CostPrice,
                StockValue = inventory.Quantity * product.CostPrice,
                UpdatedAt = inventory.UpdatedAt
            }).ToListAsync(cancellationToken);
    }

    public async Task<NotificationDocumentCounts> GetPendingApprovalCountsAsync(CancellationToken cancellationToken = default)
    {
        var pendingImports = await context.ImportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending, cancellationToken);

        var pendingDeliveryExports = await context.ExportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending && o.Type == "DELIVERY", cancellationToken);

        var pendingDamagedExports = await context.ExportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Pending && (o.Type == "DAMAGE" || o.Type == "EXPIRED"), cancellationToken);

        var pendingStockTakes = await context.StockTakes.AsNoTracking()
            .CountAsync(st => st.Status == OrderStatus.Pending, cancellationToken);

        return new NotificationDocumentCounts(
            pendingImports,
            pendingDeliveryExports,
            pendingDamagedExports,
            pendingStockTakes);
    }

    public async Task<NotificationDocumentCounts> GetRejectedOrderCountsAsync(
        int userId,
        bool includeDamagedExports,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            return new NotificationDocumentCounts(0, 0, 0, 0);

        var rejectedImports = await context.ImportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Rejected && o.CreatedBy == userId, cancellationToken);

        var rejectedDeliveryExports = await context.ExportOrders.AsNoTracking()
            .CountAsync(o => o.Status == OrderStatus.Rejected && o.CreatedBy == userId && o.Type == "DELIVERY", cancellationToken);

        var rejectedDamagedExports = includeDamagedExports
            ? await context.ExportOrders.AsNoTracking()
                .CountAsync(
                    o => o.Status == OrderStatus.Rejected &&
                         o.CreatedBy == userId &&
                         (o.Type == "DAMAGE" || o.Type == "EXPIRED"),
                    cancellationToken)
            : 0;

        var rejectedStockTakes = await context.StockTakes.AsNoTracking()
            .CountAsync(st => st.Status == OrderStatus.Rejected && st.CreatedBy == userId, cancellationToken);

        return new NotificationDocumentCounts(
            rejectedImports,
            rejectedDeliveryExports,
            rejectedDamagedExports,
            rejectedStockTakes);
    }
}
