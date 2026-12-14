using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER,EMPLOYEE")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class StockTakeController(StockTakeService stockTakes) : Controller
{
    private bool HasBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    [HttpGet]
    public async Task<IActionResult> Index(
        int? id,
        [FromQuery] StockTakeFilterRequest? filter = null,
        string? error = null)
    {
        var effectiveError = !string.IsNullOrWhiteSpace(error)
            ? error
            : TempData["ErrorMessage"] as string;
        var success = TempData["SuccessMessage"] as string;
        var hasInvalidFilterInput = HasBindingError("FromDate", "ToDate");
        var model = await stockTakes.BuildPageAsync(id, filter, User, hasInvalidFilterInput, effectiveError, success);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> PreviewProducts(int? categoryId = null)
    {
        if (HasBindingError("categoryId"))
            return BadRequest(new { message = "Nhóm sản phẩm không hợp lệ." });

        var (isValidCategory, products) = await stockTakes.GetPreviewProductsAsync(categoryId);
        if (!isValidCategory)
            return BadRequest(new { message = "Nhóm sản phẩm không tồn tại hoặc đã ngừng sử dụng." });

        return Json(new
        {
            categoryId,
            totalItems = products.Count,
            products = products.Select(p => new
            {
                productId = p.ProductId,
                sku = p.Sku,
                productName = p.ProductName,
                categoryName = p.CategoryName,
                systemQuantity = p.SystemQuantity
            })
        });
    }

    [HttpGet]
    public async Task<IActionResult> Detail(int? id = null)
    {
        if (HasBindingError("id") || id is null or <= 0)
            return BadRequest(new { message = "Mã phiếu kiểm kê không hợp lệ." });

        var detail = await stockTakes.BuildDetailAsync(id.Value, User);
        if (detail is null)
            return NotFound(new { message = "Không tìm thấy phiếu kiểm kê." });

        return PartialView("~/Views/StockTake/Partials/_StockTakeDetailContent.cshtml", detail);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateStockTakeRequest request)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Không thể tạo phiếu kiểm kê. Vui lòng kiểm tra nhóm sản phẩm và số lượng thực tế.";
            return RedirectToAction(nameof(Index));
        }

        var (result, created) = await stockTakes.CreateAsync(request, User);
        switch (result)
        {
            case CreateStockTakeResult.Forbidden:
                return Forbid();
            case CreateStockTakeResult.InvalidCategory:
                TempData["ErrorMessage"] = "Nhóm sản phẩm không tồn tại hoặc đã ngừng sử dụng.";
                return RedirectToAction(nameof(Index));
            case CreateStockTakeResult.NoProducts:
                TempData["ErrorMessage"] = "Không có sản phẩm phù hợp để kiểm kê.";
                return RedirectToAction(nameof(Index));
            case CreateStockTakeResult.InvalidQuantity:
                TempData["ErrorMessage"] = "Số lượng thực tế phải lớn hơn hoặc bằng 0.";
                return RedirectToAction(nameof(Index));
            default:
                TempData["SuccessMessage"] = $"Đã tạo phiếu kiểm kê {created!.Code}.";
                return RedirectToAction(nameof(Index), new { id = created.Id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(UpdateStockTakeRequest request)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Không thể lưu kiểm kê. Vui lòng kiểm tra mã phiếu và số lượng thực tế.";
            return RedirectToAction(nameof(Index), new { id = request.StockTakeId > 0 ? (int?)request.StockTakeId : null });
        }

        var result = await stockTakes.UpdateActualQuantitiesAsync(request, User);
        switch (result)
        {
            case UpdateStockTakeResult.Forbidden:
                return Forbid();
            case UpdateStockTakeResult.NotFound:
                return NotFound();
            case UpdateStockTakeResult.NotDraft:
                TempData["ErrorMessage"] = "Chỉ phiếu ở trạng thái Nháp mới được nhập số thực tế.";
                return RedirectToAction(nameof(Index), new { id = request.StockTakeId });
            case UpdateStockTakeResult.InvalidQuantity:
                TempData["ErrorMessage"] = "Số lượng thực tế phải lớn hơn hoặc bằng 0.";
                return RedirectToAction(nameof(Index), new { id = request.StockTakeId });
            default:
                TempData["SuccessMessage"] = "Đã lưu số lượng thực tế kiểm kê.";
                return RedirectToAction(nameof(Index), new { id = request.StockTakeId });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id)
    {
        var result = await stockTakes.SubmitAsync(id, User);
        switch (result)
        {
            case SubmitStockTakeResult.Forbidden:
                return Forbid();
            case SubmitStockTakeResult.NotFound:
                return NotFound();
            case SubmitStockTakeResult.NotDraft:
                TempData["ErrorMessage"] = "Chỉ phiếu ở trạng thái Nháp mới được gửi duyệt.";
                return RedirectToAction(nameof(Index), new { id });
            case SubmitStockTakeResult.Empty:
                TempData["ErrorMessage"] = "Phiếu kiểm kê chưa có sản phẩm, không thể gửi duyệt.";
                return RedirectToAction(nameof(Index), new { id });
            case SubmitStockTakeResult.IncompleteQuantities:
                TempData["ErrorMessage"] = "Còn sản phẩm chưa nhập số lượng thực tế. Vui lòng nhập đầy đủ và lưu trước khi gửi duyệt.";
                return RedirectToAction(nameof(Index), new { id });
            default:
                TempData["SuccessMessage"] = "Đã gửi phiếu kiểm kê sang trạng thái Chờ duyệt. Tồn kho chỉ thay đổi sau khi Admin/Manager duyệt.";
                return RedirectToAction(nameof(Index), new { id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Approve(int id)
    {
        var result = await stockTakes.ApproveAsync(id, User);
        switch (result)
        {
            case ApproveStockTakeResult.Forbidden:
                return Forbid();
            case ApproveStockTakeResult.NotFound:
                return NotFound();
            case ApproveStockTakeResult.NotPending:
                TempData["ErrorMessage"] = "Chỉ phiếu ở trạng thái Chờ duyệt mới được duyệt điều chỉnh tồn kho.";
                return RedirectToAction(nameof(Index), new { id });
            case ApproveStockTakeResult.IncompleteQuantities:
                TempData["ErrorMessage"] = "Phiếu kiểm kê còn sản phẩm chưa có số lượng thực tế, không thể duyệt.";
                return RedirectToAction(nameof(Index), new { id });
            case ApproveStockTakeResult.InsufficientStock:
                TempData["ErrorMessage"] = "Không thể duyệt vì mức điều chỉnh chênh lệch sẽ làm tồn kho hiện tại bị âm (BR-12).";
                return RedirectToAction(nameof(Index), new { id });
            case ApproveStockTakeResult.InventoryUnavailable:
                TempData["ErrorMessage"] = "Không tìm thấy bản ghi tồn kho cho sản phẩm trong phiếu kiểm kê.";
                return RedirectToAction(nameof(Index), new { id });
            default:
                TempData["SuccessMessage"] = "Đã duyệt phiếu kiểm kê, cập nhật tồn kho theo chênh lệch và ghi nhận StockMovement cùng Audit Log.";
                return RedirectToAction(nameof(Index), new { id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    [Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var result = await stockTakes.RejectAsync(id, reason, User);
        switch (result)
        {
            case RejectStockTakeResult.Forbidden:
                return Forbid();
            case RejectStockTakeResult.NotFound:
                return NotFound();
            case RejectStockTakeResult.InvalidReason:
                TempData["ErrorMessage"] = "Lý do từ chối là bắt buộc và không được vượt quá 500 ký tự (BR-07).";
                return RedirectToAction(nameof(Index), new { id });
            case RejectStockTakeResult.NotPending:
                TempData["ErrorMessage"] = "Chỉ phiếu ở trạng thái Chờ duyệt mới được từ chối.";
                return RedirectToAction(nameof(Index), new { id });
            default:
                TempData["SuccessMessage"] = "Đã từ chối phiếu kiểm kê. Tồn kho không bị thay đổi.";
                return RedirectToAction(nameof(Index), new { id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reopen(int id)
    {
        var result = await stockTakes.ReopenAsync(id, User);
        switch (result)
        {
            case ReopenStockTakeResult.Forbidden:
                return Forbid();
            case ReopenStockTakeResult.NotFound:
                return NotFound();
            case ReopenStockTakeResult.NotRejected:
                TempData["ErrorMessage"] = "Chỉ phiếu Bị từ chối mới được mở lại về trạng thái Nháp.";
                return RedirectToAction(nameof(Index), new { id });
            default:
                TempData["SuccessMessage"] = "Đã trả phiếu kiểm kê về trạng thái Nháp để chỉnh sửa và gửi lại.";
                return RedirectToAction(nameof(Index), new { id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await stockTakes.DeleteDraftAsync(id, User);
        if (result == DeleteStockTakeResult.Forbidden) return Forbid();
        if (result == DeleteStockTakeResult.NotFound) return NotFound();
        TempData[result == DeleteStockTakeResult.Deleted ? "SuccessMessage" : "ErrorMessage"] =
            result == DeleteStockTakeResult.Deleted
                ? "Đã xóa phiếu kiểm kê Nháp."
                : "Chỉ được xóa phiếu kiểm kê đang ở trạng thái Nháp.";
        return RedirectToAction(nameof(Index));
    }
}
