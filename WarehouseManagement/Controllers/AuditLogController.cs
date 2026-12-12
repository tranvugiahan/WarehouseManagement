using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN")]
public class AuditLogController(AuditLogService auditLogs) : Controller
{
    private bool HasFilterBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] AuditLogFilterRequest? filter = null)
    {
        Response.Headers.CacheControl = "no-store";
        var hasInvalidFilter = HasFilterBindingError(
            nameof(AuditLogFilterRequest.UserId),
            nameof(AuditLogFilterRequest.FromDate),
            nameof(AuditLogFilterRequest.ToDate),
            nameof(AuditLogFilterRequest.Page),
            nameof(AuditLogFilterRequest.PageSize));

        var (result, model) = await auditLogs.GetPageAsync(User, filter, hasInvalidFilter);
        if (result == AuditLogQueryResult.Forbidden || model is null)
            return Forbid();

        return View(model);
    }
}
