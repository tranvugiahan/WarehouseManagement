using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
}
