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
        DateOnly? toDate = null,
        int page = 1)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilterInput = HasBindingError("kind", "fromDate", "toDate");
        var model = await reports.GetAsync(kind, fromDate, toDate, hasInvalidFilterInput, page: page);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        ReportKind kind = ReportKind.Movement,
        DateOnly? fromDate = null,
        DateOnly? toDate = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilterInput = HasBindingError("kind", "fromDate", "toDate");
        var result = await exports.ExportReportAsync(User, format, kind, fromDate, toDate, hasInvalidFilterInput);

        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            var model = await reports.GetAsync(kind, fromDate, toDate, hasInvalidFilterInput, page: 1);
            model.Error = result.ErrorMessage ?? ReportService.InvalidFilterMessage;
            return View("Index", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }
}
