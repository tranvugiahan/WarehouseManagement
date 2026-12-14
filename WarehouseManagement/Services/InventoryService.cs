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
    Task<List<VLowStockAlert>> GetLowStockAlertsAsync();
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
        Keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim(),
        Page = input?.Page > 0 ? input.Page : 1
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

    public async Task<List<VStockMovementHistory>> GetStockMovementsAsync(int productId)
    {
        if (productId <= 0)
            return [];

        var movements = await store.GetStockMovementsAsync(productId);
        return movements
            .OrderByDescending(item => ToGmt7(item.CreatedAt))
            .ThenByDescending(item => item.Id)
            .ToList();
    }

    public static DateTime ToGmt7(DateTime timestamp)
    {
        if (timestamp.Kind == DateTimeKind.Utc)
            return DateTime.SpecifyKind(timestamp.Add(AuditLogPolicy.Gmt7Offset), DateTimeKind.Unspecified);

        if (timestamp.Kind == DateTimeKind.Local)
            return DateTime.SpecifyKind(timestamp.ToUniversalTime().Add(AuditLogPolicy.Gmt7Offset), DateTimeKind.Unspecified);

        return timestamp;
    }

    public static string FormatGmt7Timestamp(DateTime timestamp) =>
        ToGmt7(timestamp).ToString("dd/MM/yyyy HH:mm:ss");

    public static string MovementTypeDisplayName(string? type) =>
        (type?.Trim().ToUpperInvariant()) switch
        {
            "IMPORT" => "Nhập kho",
            "EXPORT" => "Xuất kho",
            "EXPORT_DELIVERY" => "Xuất giao hàng",
            "EXPORT_DAMAGE" => "Xuất hàng hỏng",
            "EXPORT_EXPIRED" => "Xuất hàng hết hạn",
            "REVERSAL" => "Hoàn tác nhập/xuất kho",
            "ADJUST_IN" => "Điều chỉnh tăng",
            "ADJUST_OUT" => "Điều chỉnh giảm",
            "STOCKTAKE" or "STOCKTAKE_ADJUST" or "ADJUST" or "ADJUSTMENT" => "Điều chỉnh kiểm kê",
            _ => string.IsNullOrWhiteSpace(type) ? "—" : type.Trim()
        };

    public static string ReferenceTypeDisplayName(string? referenceType) =>
        (referenceType?.Trim().ToUpperInvariant()) switch
        {
            "IMPORT" or "IMPORT_ORDER" => "Phiếu nhập",
            "EXPORT" or "EXPORT_ORDER" => "Phiếu xuất",
            "STOCKTAKE" or "STOCK_TAKE" => "Phiếu kiểm kê",
            _ => string.IsNullOrWhiteSpace(referenceType) ? "Chứng từ" : referenceType.Trim()
        };

    public static bool IsLowStockAlert(int quantity, int minimumStock, string? productStatus = "ACTIVE") =>
        string.Equals(productStatus?.Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase) &&
        quantity <= minimumStock;

    public static LowStockAlertLevel ClassifyLowStockLevel(int quantity, int minimumStock)
    {
        if (quantity <= 0)
            return LowStockAlertLevel.OutOfStock;

        if (quantity < minimumStock)
            return LowStockAlertLevel.BelowMinimum;

        return LowStockAlertLevel.AtMinimum;
    }

    public static string LowStockLevelDisplayName(LowStockAlertLevel level) =>
        level switch
        {
            LowStockAlertLevel.OutOfStock => "Hết hàng",
            LowStockAlertLevel.BelowMinimum => "Dưới ngưỡng",
            _ => "Bằng ngưỡng"
        };

    public static string LowStockLevelKey(LowStockAlertLevel level) =>
        level switch
        {
            LowStockAlertLevel.OutOfStock => "out-of-stock",
            LowStockAlertLevel.BelowMinimum => "below-minimum",
            _ => "at-minimum"
        };

    public static List<LowStockAlertItem> BuildLowStockAlerts(IEnumerable<VLowStockAlert> rows) =>
        rows
            .Where(item => IsLowStockAlert(item.Quantity, item.MinimumStock, item.ProductStatus))
            .OrderBy(item => item.Quantity <= 0 ? 0 : item.Quantity < item.MinimumStock ? 1 : 2)
            .ThenBy(item => item.Quantity - item.MinimumStock)
            .ThenBy(item => item.Quantity)
            .ThenBy(item => item.ProductName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.ProductId)
            .Select(item => new LowStockAlertItem(
                item.ProductId,
                item.Sku,
                item.ProductName,
                item.CategoryName,
                item.UnitName,
                item.Quantity,
                item.MinimumStock,
                ClassifyLowStockLevel(item.Quantity, item.MinimumStock)))
            .ToList();

    public async Task<List<LowStockAlertItem>> GetLowStockAlertsAsync()
    {
        var rows = await store.GetLowStockAlertsAsync();
        return BuildLowStockAlerts(rows);
    }

    public async Task<List<CategoryInventorySummary>> GetCategorySummariesAsync(int? categoryId = null)
    {
        var normalized = NormalizeFilter(new InventoryFilterRequest { CategoryId = categoryId });
        var items = await store.GetCurrentInventoryAsync(normalized);
        return SummarizeByCategory(items);
    }

    public async Task<InventoryPageViewModel> BuildPageModelAsync(
        InventoryPageViewModel expiryPage,
        InventoryFilterRequest? filter = null,
        bool hasInvalidFilterInput = false,
        bool canViewFinancialMetrics = false,
        string? lowStockLevel = null)
    {
        var categories = await store.GetFilterCategoriesAsync();
        var products = await store.GetFilterProductsAsync();
        var normalizedLowStockLevel = lowStockLevel is "out-of-stock" or "below-minimum" or "at-minimum" or "in-stock-low"
            ? lowStockLevel
            : "all";
        var allLowStockAlerts = await GetLowStockAlertsAsync();
        var lowStockSummaryCount = allLowStockAlerts.Count;
        var outOfStockSummaryCount = allLowStockAlerts.Count(item => item.IsOutOfStock);
        var belowMinimumSummaryCount = allLowStockAlerts.Count(item => item.IsBelowMinimum);
        var atMinimumSummaryCount = allLowStockAlerts.Count(item => item.IsAtMinimum);
        var lowStockAlerts = allLowStockAlerts;
        if (normalizedLowStockLevel != "all")
        {
            var requestedLevel = normalizedLowStockLevel switch
            {
                "out-of-stock" => LowStockAlertLevel.OutOfStock,
                "below-minimum" => LowStockAlertLevel.BelowMinimum,
                _ => LowStockAlertLevel.AtMinimum
            };
            lowStockAlerts = lowStockAlerts.Where(item => normalizedLowStockLevel == "in-stock-low"
                ? item.Quantity > 0
                : item.Level == requestedLevel).ToList();
        }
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
                ExpiryAlertProductCount = expiryPage.ExpiryAlertProductCount,
                ExpiredAlertCount = expiryPage.ExpiredAlertCount,
                ExpiringAlertCount = expiryPage.ExpiringAlertCount,
                Alerts = expiryPage.Alerts,
                LowStockAlerts = lowStockAlerts,
                LowStockLevelFilter = normalizedLowStockLevel,
                LowStockSummaryCount = lowStockSummaryCount,
                OutOfStockSummaryCount = outOfStockSummaryCount,
                BelowMinimumSummaryCount = belowMinimumSummaryCount,
                AtMinimumSummaryCount = atMinimumSummaryCount,
                InventoryFilter = normalized,
                InventoryFilterError = InvalidFilterMessage,
                Items = [],
                CategorySummaries = [],
                CanViewFinancialMetrics = canViewFinancialMetrics,
                FilterCategories = categories,
                FilterProducts = products
            };
        }

        var snapshot = await GetInventoryAsync(normalized);
        const int pageSize = 10;
        var totalItemCount = snapshot.Items.Count;
        var page = Math.Clamp(normalized.Page, 1, Math.Max(1, (int)Math.Ceiling(totalItemCount / (double)pageSize)));
        var items = snapshot.Items.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var movements = normalized.ProductId.HasValue
            ? await GetStockMovementsAsync(normalized.ProductId.Value)
            : [];
        string? selectedProductLabel = null;
        if (normalized.ProductId.HasValue)
        {
            var matchedProduct = products.FirstOrDefault(p => p.Id == normalized.ProductId.Value);
            if (matchedProduct is not null)
            {
                selectedProductLabel = $"{matchedProduct.Sku} - {matchedProduct.Name}";
            }
            else
            {
                var matchedItem = snapshot.Items.FirstOrDefault(i => i.ProductId == normalized.ProductId.Value);
                if (matchedItem is not null)
                    selectedProductLabel = $"{matchedItem.Sku} - {matchedItem.ProductName}";
            }
        }

        return new InventoryPageViewModel
        {
            Filter = expiryPage.Filter,
            WarningThresholdDays = expiryPage.WarningThresholdDays,
            UrgentThresholdDays = expiryPage.UrgentThresholdDays,
            ExpiredProductCount = expiryPage.ExpiredProductCount,
            ExpiringProductCount = expiryPage.ExpiringProductCount,
            ExpiryAlertProductCount = expiryPage.ExpiryAlertProductCount,
            ExpiredAlertCount = expiryPage.ExpiredAlertCount,
            ExpiringAlertCount = expiryPage.ExpiringAlertCount,
            Alerts = expiryPage.Alerts,
            LowStockAlerts = lowStockAlerts,
            LowStockLevelFilter = normalizedLowStockLevel,
            LowStockSummaryCount = lowStockSummaryCount,
            OutOfStockSummaryCount = outOfStockSummaryCount,
            BelowMinimumSummaryCount = belowMinimumSummaryCount,
            AtMinimumSummaryCount = atMinimumSummaryCount,
            InventoryFilter = snapshot.Filter,
            InventoryFilterError = null,
            Items = items,
            TotalItemCount = totalItemCount,
            Page = page,
            PageSize = pageSize,
            CategorySummaries = snapshot.CategorySummaries,
            Movements = movements,
            SelectedMovementProductId = normalized.ProductId,
            SelectedMovementProductLabel = selectedProductLabel,
            CanViewFinancialMetrics = canViewFinancialMetrics,
            FilterCategories = categories,
            FilterProducts = products
        };
    }
}
