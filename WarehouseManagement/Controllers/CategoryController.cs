using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class CategoryController(UnitService units) : Controller
{
    public async Task<IActionResult> Index()
    {
        var unitList = await units.GetAllAsync();
        return View(unitList);
    }
}
