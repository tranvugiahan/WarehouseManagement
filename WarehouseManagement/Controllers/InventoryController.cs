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
        [FromQuery] InventoryFilterRequest? inventoryFilter = null)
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
            canViewFinancialMetrics);
        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        string? filter = null,
        [FromQuery] InventoryFilterRequest? inventoryFilter = null)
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
                canViewFinancialMetrics);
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
