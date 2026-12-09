using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class InventoryController(ExpiryAlertService alerts) : Controller
{
    public async Task<IActionResult> Index(string? filter)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return View(await alerts.GetPageAsync(filter));
    }
}
