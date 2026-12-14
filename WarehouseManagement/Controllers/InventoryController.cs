using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class InventoryController(ExpiryAlertService alerts, InventoryService inventory) : Controller
{
    private bool HasFilterBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    public async Task<IActionResult> Index(
        string? filter = null,
        [FromQuery] InventoryFilterRequest? inventoryFilter = null,
        string? lowStockLevel = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var expiryPage = await alerts.GetPageAsync(filter);
        var hasInvalidInventoryFilter = HasFilterBindingError(
            nameof(InventoryFilterRequest.ProductId),
            nameof(InventoryFilterRequest.CategoryId),
            $"inventoryFilter.{nameof(InventoryFilterRequest.ProductId)}",
            $"inventoryFilter.{nameof(InventoryFilterRequest.CategoryId)}");
        var canViewFinancialMetrics = User.IsInRole("ADMIN") || User.IsInRole("MANAGER");
        var model = await inventory.BuildPageModelAsync(
            expiryPage,
            inventoryFilter,
            hasInvalidInventoryFilter,
            canViewFinancialMetrics,
            lowStockLevel);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Movements(int? productId = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidProductId = HasFilterBindingError("productId");
        if (hasInvalidProductId || productId is null or <= 0)
            return BadRequest(new { message = InventoryService.InvalidFilterMessage });

        var product = await inventory.GetProductStockAsync(productId.Value);
        if (product is null)
            return NotFound(new { message = "Không tìm thấy thông tin tồn kho của sản phẩm." });

        var movements = await inventory.GetStockMovementsAsync(productId.Value);
        var isActive = string.Equals(product.ProductStatus?.Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase);
        var isLowStock = InventoryService.IsLowStockAlert(product.Quantity, product.MinimumStock, product.ProductStatus);
        var (statusKey, statusLabel) = !isActive
            ? ("inactive", "Ngừng bán")
            : isLowStock
                ? (
                    InventoryService.LowStockLevelKey(InventoryService.ClassifyLowStockLevel(product.Quantity, product.MinimumStock)),
                    InventoryService.LowStockLevelDisplayName(InventoryService.ClassifyLowStockLevel(product.Quantity, product.MinimumStock))
                )
                : ("ok", "Đủ tồn");

        return Json(new
        {
            product = new
            {
                id = product.ProductId,
                sku = product.Sku,
                name = product.ProductName,
                categoryName = product.CategoryName,
                unitName = product.UnitName,
                quantity = product.Quantity,
                minimumStock = product.MinimumStock,
                statusKey,
                statusLabel
            },
            movements = movements.Select(m => new
            {
                id = m.Id,
                timestamp = InventoryService.FormatGmt7Timestamp(m.CreatedAt),
                type = m.Type,
                typeLabel = InventoryService.MovementTypeDisplayName(m.Type),
                referenceType = m.ReferenceType,
                referenceLabel = InventoryService.ReferenceTypeDisplayName(m.ReferenceType),
                referenceId = m.ReferenceId,
                quantity = m.Quantity,
                quantityBefore = m.QuantityBefore,
                quantityAfter = m.QuantityAfter,
                createdByName = string.IsNullOrWhiteSpace(m.CreatedByName) ? "—" : m.CreatedByName
            })
        });
    }

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        string? filter = null,
        [FromQuery] InventoryFilterRequest? inventoryFilter = null,
        string? lowStockLevel = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidInventoryFilter = HasFilterBindingError(
            nameof(InventoryFilterRequest.ProductId),
            nameof(InventoryFilterRequest.CategoryId),
            $"inventoryFilter.{nameof(InventoryFilterRequest.ProductId)}",
            $"inventoryFilter.{nameof(InventoryFilterRequest.CategoryId)}");

        var result = await exports.ExportInventoryAsync(User, format, inventoryFilter, hasInvalidInventoryFilter);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            var expiryPage = await alerts.GetPageAsync(filter);
            var canViewFinancialMetrics = User.IsInRole("ADMIN") || User.IsInRole("MANAGER");
            var model = await inventory.BuildPageModelAsync(
                expiryPage,
                inventoryFilter,
                hasInvalidInventoryFilter,
                canViewFinancialMetrics,
                lowStockLevel);
            model.InventoryFilterError = result.ErrorMessage ?? InventoryService.InvalidFilterMessage;
            return View("Index", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> ExportMovements(
        [FromServices] ExportService exports,
        string? format = null,
        int? productId = null,
        string? filter = null,
        [FromQuery] InventoryFilterRequest? inventoryFilter = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidProductId = HasFilterBindingError("productId", nameof(InventoryFilterRequest.ProductId));
        var effectiveProductId = productId ?? inventoryFilter?.ProductId;

        var result = await exports.ExportStockMovementsAsync(User, format, effectiveProductId, hasInvalidProductId);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = result.Status == ExportOperationStatus.NotFound
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status400BadRequest;
            var expiryPage = await alerts.GetPageAsync(filter);
            var canViewFinancialMetrics = User.IsInRole("ADMIN") || User.IsInRole("MANAGER");
            var model = await inventory.BuildPageModelAsync(
                expiryPage,
                inventoryFilter,
                hasInvalidProductId,
                canViewFinancialMetrics);
            model.InventoryFilterError = result.ErrorMessage ?? ExportService.InvalidProductMessage;
            return View("Index", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }
}
