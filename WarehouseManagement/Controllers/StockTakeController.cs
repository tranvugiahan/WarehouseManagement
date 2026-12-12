using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER,EMPLOYEE")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class StockTakeController(StockTakeService stockTakes) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? id, string? error)
    {
        var effectiveError = !string.IsNullOrWhiteSpace(error)
            ? error
            : TempData["ErrorMessage"] as string;
        var success = TempData["SuccessMessage"] as string;
        var model = await stockTakes.BuildPageAsync(id, effectiveError, success);
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateStockTakeRequest request)
    {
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
            default:
                TempData["SuccessMessage"] = $"Đã tạo phiếu kiểm kê {created!.Code}.";
                return RedirectToAction(nameof(Index), new { id = created.Id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(UpdateStockTakeRequest request)
    {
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
}
