using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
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

    [HttpGet]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        [FromQuery] AuditLogFilterRequest? filter = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilter = HasFilterBindingError(
            nameof(AuditLogFilterRequest.UserId),
            nameof(AuditLogFilterRequest.FromDate),
            nameof(AuditLogFilterRequest.ToDate),
            nameof(AuditLogFilterRequest.Page),
            nameof(AuditLogFilterRequest.PageSize));

        var result = await exports.ExportAuditLogsAsync(User, format, filter, hasInvalidFilter);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            var (pageResult, model) = await auditLogs.GetPageAsync(User, filter, hasInvalidFilter);
            if (pageResult == AuditLogQueryResult.Forbidden || model is null)
                return Forbid();
            model.FilterError = result.ErrorMessage ?? model.FilterError ?? ExportService.InvalidFormatMessage;
            return View("Index", model);
        }

        if (result.File.IsTruncated)
        {
            Response.Headers["X-Export-Truncated"] = "true";
            if (result.File.TotalMatchingCount.HasValue)
                Response.Headers["X-Export-Total-Count"] = result.File.TotalMatchingCount.Value.ToString();
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }
}
