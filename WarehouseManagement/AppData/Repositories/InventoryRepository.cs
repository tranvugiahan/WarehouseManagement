using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class InventoryRepository(WarehouseDbContext context) : IInventoryStore
{
    public Task<List<VInventoryStatus>> GetCurrentInventoryAsync(InventoryFilterRequest? filter = null) =>
        InventoryService.ApplyFilter(context.VInventoryStatuses.AsNoTracking(), filter)
            .OrderBy(item => item.CategoryName)
            .ThenBy(item => item.ProductName)
            .ThenBy(item => item.ProductId)
            .ToListAsync();

    public Task<VInventoryStatus?> GetProductInventoryAsync(int productId) =>
        context.VInventoryStatuses.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ProductId == productId);

    public Task<List<VLowStockAlert>> GetLowStockAlertsAsync() =>
        context.VLowStockAlerts.AsNoTracking()
            .OrderBy(item => item.Quantity <= 0 ? 0 : item.Quantity < item.MinimumStock ? 1 : 2)
            .ThenBy(item => item.Quantity - item.MinimumStock)
            .ThenBy(item => item.Quantity)
            .ThenBy(item => item.ProductName)
            .ThenBy(item => item.ProductId)
            .ToListAsync();

    public Task<List<VStockMovementHistory>> GetStockMovementsAsync(int productId) =>
        context.VStockMovementHistories.AsNoTracking()
            .Where(item => item.ProductId == productId)
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .ToListAsync();

    public Task<List<Category>> GetFilterCategoriesAsync() =>
        context.Categories.AsNoTracking()
            .OrderBy(category => category.Status != "ACTIVE")
            .ThenBy(category => category.Name)
            .ThenBy(category => category.Id)
            .ToListAsync();

    public Task<List<Product>> GetFilterProductsAsync() =>
        context.Products.AsNoTracking()
            .OrderBy(product => product.Status != "ACTIVE")
            .ThenBy(product => product.Name)
            .ThenBy(product => product.Id)
            .ToListAsync();
}
