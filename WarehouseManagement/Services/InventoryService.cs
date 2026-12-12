using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public sealed record InventorySnapshot(
    InventoryFilterRequest Filter,
    IReadOnlyList<VInventoryStatus> Items,
    IReadOnlyList<CategoryInventorySummary> CategorySummaries);

public interface IInventoryStore
{
    Task<List<VInventoryStatus>> GetCurrentInventoryAsync(InventoryFilterRequest? filter = null);
    Task<VInventoryStatus?> GetProductInventoryAsync(int productId);
    Task<List<VStockMovementHistory>> GetStockMovementsAsync(int productId);
    Task<List<Category>> GetFilterCategoriesAsync();
    Task<List<Product>> GetFilterProductsAsync();
}

public sealed class InventoryService(IInventoryStore store)
{
    public const string InvalidFilterMessage =
        "Điều kiện tra cứu tồn kho không hợp lệ. Vui lòng kiểm tra lại sản phẩm hoặc nhóm hàng.";

    public static InventoryFilterRequest NormalizeFilter(InventoryFilterRequest? input) => new()
    {
        ProductId = input?.ProductId is > 0 ? input.ProductId : null,
        CategoryId = input?.CategoryId is > 0 ? input.CategoryId : null,
        Keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim()
    };

    public static IQueryable<VInventoryStatus> ApplyFilter(
        IQueryable<VInventoryStatus> query, InventoryFilterRequest? input)
    {
        var filter = NormalizeFilter(input);

        if (filter.ProductId.HasValue)
        {
            var productId = filter.ProductId.Value;
            query = query.Where(item => item.ProductId == productId);
        }

        if (filter.CategoryId.HasValue)
        {
            var categoryId = filter.CategoryId.Value;
            query = query.Where(item => item.CategoryId == categoryId);
        }

        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var keyword = filter.Keyword.ToLower();
            query = query.Where(item =>
                (item.Sku != null && item.Sku.ToLower().Contains(keyword)) ||
                (item.Barcode != null && item.Barcode.ToLower().Contains(keyword)) ||
                (item.ProductName != null && item.ProductName.ToLower().Contains(keyword)) ||
                (item.CategoryName != null && item.CategoryName.ToLower().Contains(keyword)));
        }

        return query;
    }

    public static List<CategoryInventorySummary> SummarizeByCategory(IEnumerable<VInventoryStatus> items) =>
        items
            .GroupBy(item => item.CategoryId)
            .Select(group => new CategoryInventorySummary(
                group.Key,
                group.First().CategoryName ?? string.Empty,
                group.Count(),
                group.Sum(item => (long)item.Quantity),
                group.Sum(item => item.StockValue ?? item.Quantity * item.CostPrice)))
            .OrderBy(summary => summary.CategoryName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(summary => summary.CategoryId)
            .ToList();

    public async Task<InventorySnapshot> GetInventoryAsync(InventoryFilterRequest? filter = null)
    {
        var normalized = NormalizeFilter(filter);
        var items = await store.GetCurrentInventoryAsync(normalized);
        var summaries = SummarizeByCategory(items);
        return new InventorySnapshot(normalized, items, summaries);
    }

    public Task<VInventoryStatus?> GetProductStockAsync(int productId) =>
        productId <= 0 ? Task.FromResult<VInventoryStatus?>(null) : store.GetProductInventoryAsync(productId);

    public Task<List<VStockMovementHistory>> GetStockMovementsAsync(int productId) =>
        productId <= 0 ? Task.FromResult<List<VStockMovementHistory>>([]) : store.GetStockMovementsAsync(productId);

    public async Task<List<CategoryInventorySummary>> GetCategorySummariesAsync(int? categoryId = null)
    {
        var normalized = NormalizeFilter(new InventoryFilterRequest { CategoryId = categoryId });
        var items = await store.GetCurrentInventoryAsync(normalized);
        return SummarizeByCategory(items);
    }

    public async Task<InventoryPageViewModel> BuildPageModelAsync(
        InventoryPageViewModel expiryPage,
        InventoryFilterRequest? filter = null,
        bool hasInvalidFilterInput = false)
    {
        var categories = await store.GetFilterCategoriesAsync();
        var products = await store.GetFilterProductsAsync();
        var normalized = NormalizeFilter(filter);

        if (hasInvalidFilterInput)
        {
            return new InventoryPageViewModel
            {
                Filter = expiryPage.Filter,
                WarningThresholdDays = expiryPage.WarningThresholdDays,
                UrgentThresholdDays = expiryPage.UrgentThresholdDays,
                ExpiredProductCount = expiryPage.ExpiredProductCount,
                ExpiringProductCount = expiryPage.ExpiringProductCount,
                ExpiredAlertCount = expiryPage.ExpiredAlertCount,
                ExpiringAlertCount = expiryPage.ExpiringAlertCount,
                Alerts = expiryPage.Alerts,
                InventoryFilter = normalized,
                InventoryFilterError = InvalidFilterMessage,
                Items = [],
                CategorySummaries = [],
                FilterCategories = categories,
                FilterProducts = products
            };
        }

        var snapshot = await GetInventoryAsync(normalized);
        var movements = normalized.ProductId.HasValue
            ? await GetStockMovementsAsync(normalized.ProductId.Value)
            : [];
        return new InventoryPageViewModel
        {
            Filter = expiryPage.Filter,
            WarningThresholdDays = expiryPage.WarningThresholdDays,
            UrgentThresholdDays = expiryPage.UrgentThresholdDays,
            ExpiredProductCount = expiryPage.ExpiredProductCount,
            ExpiringProductCount = expiryPage.ExpiringProductCount,
            ExpiredAlertCount = expiryPage.ExpiredAlertCount,
            ExpiringAlertCount = expiryPage.ExpiringAlertCount,
            Alerts = expiryPage.Alerts,
            InventoryFilter = snapshot.Filter,
            InventoryFilterError = null,
            Items = snapshot.Items,
            CategorySummaries = snapshot.CategorySummaries,
            Movements = movements,
            SelectedMovementProductId = normalized.ProductId,
            FilterCategories = categories,
            FilterProducts = products
        };
    }
}
