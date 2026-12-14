using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public sealed class NotificationChangeFilter(INotificationBroadcaster broadcaster) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var result = await next();
        if (!HttpMethods.IsPost(context.HttpContext.Request.Method) || context.Controller is not Controller controller ||
            result.Exception is not null || result.Result is not RedirectToActionResult)
            return;

        // The order controllers also redirect on failed transitions.
        context.ActionDescriptor.RouteValues.TryGetValue("action", out var action);
        var relevant = controller switch
        {
            ProductController => true,
            ImportOrderController or ExportOrderController =>
                action is "Submit" or "Approve" or "Reject" or "Reopen" or "Cancel" ||
                (action is "Create" or "Update" && IsCombinedSubmit(context.ActionArguments)),
            StockTakeController =>
                action is "Submit" or "Approve" or "Reject" or "Reopen" or "Cancel",
            _ => false
        };

        if (relevant && controller.TempData.Peek("SuccessMessage") is not null &&
            controller.TempData.Peek("ErrorMessage") is null)
            broadcaster.NotifyChanged();
    }

    private static bool IsCombinedSubmit(IDictionary<string, object?> arguments) =>
        arguments.Values.Any(value => value is
            CreateImportOrderRequest { SubmitAfterCreate: true } or
            CreateExportOrderRequest { SubmitAfterCreate: true } or
            UpdateImportOrderRequest { SubmitAfterSave: true } or
            UpdateExportOrderRequest { SubmitAfterSave: true });
}
