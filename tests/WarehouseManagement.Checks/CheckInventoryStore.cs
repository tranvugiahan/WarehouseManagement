using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal sealed class CheckInventoryStore : IInventoryStore
{
    public List<VInventoryStatus> Rows { get; set; } = [];
    public List<VStockMovementHistory> Movements { get; set; } = [];
    public List<Category> Categories { get; set; } = [];
    public List<Product> Products { get; set; } = [];
    public List<VLowStockAlert> LowStockAlerts { get; set; } = [];

    public Task<List<VLowStockAlert>> GetLowStockAlertsAsync() =>
        Task.FromResult((LowStockAlerts.Count > 0
            ? LowStockAlerts
            : Rows.Where(row => InventoryService.IsLowStockAlert(row.Quantity, row.MinimumStock, row.ProductStatus))
            .Select(row => new VLowStockAlert
            {
                ProductId = row.ProductId, Sku = row.Sku, ProductName = row.ProductName,
                CategoryName = row.CategoryName, UnitName = row.UnitName, ProductStatus = row.ProductStatus,
                Quantity = row.Quantity, MinimumStock = row.MinimumStock
            }).ToList()));

    public Task<List<VInventoryStatus>> GetCurrentInventoryAsync(InventoryFilterRequest? filter = null) =>
        Task.FromResult(
            InventoryService.ApplyFilter(Rows.AsQueryable(), filter)
                .OrderBy(item => item.CategoryName)
                .ThenBy(item => item.ProductName)
                .ThenBy(item => item.ProductId)
                .ToList());

    public Task<VInventoryStatus?> GetProductInventoryAsync(int productId) =>
        Task.FromResult(Rows.SingleOrDefault(item => item.ProductId == productId));

    public Task<List<VStockMovementHistory>> GetStockMovementsAsync(int productId) =>
        Task.FromResult(Movements
            .Where(item => item.ProductId == productId)
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id)
            .ToList());

    public Task<List<Category>> GetFilterCategoriesAsync() =>
        Task.FromResult(Categories
            .OrderBy(category => category.Status != "ACTIVE")
            .ThenBy(category => category.Name)
            .ThenBy(category => category.Id)
            .ToList());

    public Task<List<Product>> GetFilterProductsAsync() =>
        Task.FromResult(Products
            .OrderBy(product => product.Status != "ACTIVE")
            .ThenBy(product => product.Name)
            .ThenBy(product => product.Id)
            .ToList());
}
