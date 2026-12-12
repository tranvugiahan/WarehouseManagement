using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class ReportController(ReportService reports) : Controller
{
    public async Task<IActionResult> Index(ReportKind kind = ReportKind.Movement, DateOnly? fromDate = null, DateOnly? toDate = null)
        => View(await reports.GetAsync(kind, fromDate, toDate));
}
