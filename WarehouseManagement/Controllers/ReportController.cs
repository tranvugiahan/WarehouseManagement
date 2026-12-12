using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class ReportController(ReportService reports) : Controller
{
    private bool HasBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    [HttpGet]
    public async Task<IActionResult> Index(
        ReportKind kind = ReportKind.Movement,
        DateOnly? fromDate = null,
        DateOnly? toDate = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilterInput = HasBindingError("kind", "fromDate", "toDate");
        var model = await reports.GetAsync(kind, fromDate, toDate, hasInvalidFilterInput);
        return View(model);
    }
}
