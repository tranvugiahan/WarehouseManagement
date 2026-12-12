using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER,EMPLOYEE")]
public class HomeController(DashboardService dashboard) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var (result, model) = await dashboard.BuildDashboardAsync(User);
        if (result == DashboardResult.Forbidden || model is null)
            return Forbid();

        return View(model);
    }
}
