using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class ImportOrderController(OrderService orders, ProductService products, SupplierService suppliers) : Controller
{
    public async Task<IActionResult> Index() => await ShowEntryAsync(new());

    private async Task<IActionResult> ShowEntryAsync(OrderEntryPageViewModel model)
    {
        model.Products = await products.GetAllAsync();
        model.Suppliers = (await suppliers.GetAllAsync()).Where(s => s.Status == "ACTIVE").ToList();
        model.Imports = await orders.GetImportTotalsAsync();
        return View("Index", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> CreateEntry([Bind(Prefix = "Entry")] OrderEntryRequest request)
    {
        if (ModelState.IsValid)
        {
            var error = await orders.CreateEntryAsync(request, User, true);
            if (error is null)
            {
                TempData["SuccessMessage"] = "Đã lưu phiếu nhập nháp. Phiếu chưa được gửi duyệt.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, error);
        }
        return await ShowEntryAsync(new OrderEntryPageViewModel { Entry = request, OpenEntry = true });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await orders.CancelAsync(id, reason, User, true);
        if (result == CancelOrderResult.Forbidden) return Forbid();
        if (result == CancelOrderResult.NotFound) return NotFound();
        if (result == CancelOrderResult.InvalidReason) return BadRequest("Lý do hủy là bắt buộc và không quá 500 ký tự.");
        TempData[result == CancelOrderResult.Cancelled ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            CancelOrderResult.Cancelled => "Đã hủy phiếu nhập và hoàn tác tồn kho.",
            CancelOrderResult.NotApproved => "Chỉ phiếu Đã duyệt mới được hủy.",
            CancelOrderResult.InsufficientStock => "Không thể hủy vì tồn kho sau hoàn tác sẽ âm.",
            _ => "Không tìm thấy tồn kho cho sản phẩm trong phiếu."
        };
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var result = await orders.RejectAsync(id, reason, User, true);
        if (result == RejectOrderResult.Forbidden) return Forbid();
        if (result == RejectOrderResult.NotFound) return NotFound();
        if (result == RejectOrderResult.InvalidReason) return BadRequest("Lý do từ chối là bắt buộc và không quá 500 ký tự.");
        TempData[result == RejectOrderResult.Rejected ? "SuccessMessage" : "ErrorMessage"] =
            result == RejectOrderResult.Rejected ? "Đã từ chối phiếu nhập." : "Chỉ phiếu Chờ duyệt mới được từ chối.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Reopen(int id)
    {
        var result = await orders.ReopenAsync(id, User, true);
        if (result == ReopenOrderResult.Forbidden) return Forbid();
        if (result == ReopenOrderResult.NotFound) return NotFound();
        TempData[result == ReopenOrderResult.Reopened ? "SuccessMessage" : "ErrorMessage"] =
            result == ReopenOrderResult.Reopened ? "Đã trả phiếu nhập về Nháp." : "Chỉ phiếu Bị từ chối mới được trả về Nháp.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Approve(int id)
    {
        var result = await orders.ApproveAsync(id, User, true);
        if (result == ApproveOrderResult.Forbidden) return Forbid();
        if (result == ApproveOrderResult.NotFound) return NotFound();
        TempData[result == ApproveOrderResult.Approved ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            ApproveOrderResult.Approved => "Đã duyệt phiếu nhập.",
            ApproveOrderResult.NotPending => "Chỉ phiếu Chờ duyệt mới được duyệt.",
            _ => "Không thể cập nhật tồn kho cho phiếu nhập."
        };
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> AddDetails(int id, AddImportDetailsRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.AddImportDetailsAsync(id, request, User);
        if (result == AddDetailsResult.Forbidden) return Forbid();
        if (result == AddDetailsResult.NotFound) return NotFound();
        if (result != AddDetailsResult.Added) return BadRequest(result switch
        {
            AddDetailsResult.NotDraft => "Chỉ được thêm chi tiết vào phiếu Nháp.",
            AddDetailsResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            _ => "Thông tin chi tiết không hợp lệ."
        });
        TempData["SuccessMessage"] = "Đã thêm chi tiết phiếu nhập.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Update(int id, UpdateImportOrderRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.UpdateImportAsync(id, request, User);
        if (result == UpdateOrderResult.Forbidden) return Forbid();
        if (result == UpdateOrderResult.NotFound) return NotFound();
        if (result == UpdateOrderResult.Invalid) return BadRequest("Thông tin phiếu hoặc chi tiết không hợp lệ.");
        TempData[result == UpdateOrderResult.Updated ? "SuccessMessage" : "ErrorMessage"] =
            result == UpdateOrderResult.Updated ? "Đã cập nhật phiếu nhập Nháp." : "Chỉ được sửa phiếu Nháp.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await orders.DeleteDraftAsync(id, User, true);
        if (result == DeleteOrderResult.Forbidden) return Forbid();
        if (result == DeleteOrderResult.NotFound) return NotFound();
        TempData[result == DeleteOrderResult.Deleted ? "SuccessMessage" : "ErrorMessage"] =
            result == DeleteOrderResult.Deleted ? "Đã xóa phiếu nhập Nháp." : "Chỉ được xóa phiếu Nháp chưa từng gửi duyệt.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Copy(int id)
    {
        var result = await orders.CopyAsync(id, User, true);
        if (result == CopyOrderResult.Forbidden) return Forbid();
        if (result == CopyOrderResult.NotFound) return NotFound();
        TempData[result == CopyOrderResult.Created ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            CopyOrderResult.Created => "Đã sao chép phiếu nhập thành phiếu Nháp mới.",
            CopyOrderResult.SupplierUnavailable => "Nhà cung cấp đã ngừng sử dụng hoặc không tồn tại.",
            _ => "Phiếu có sản phẩm đã ngừng kinh doanh hoặc không tồn tại."
        };
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Submit(int id)
    {
        var result = await orders.SubmitAsync(id, User, true);
        if (result == SubmitOrderResult.Forbidden) return Forbid();
        if (result == SubmitOrderResult.NotFound) return NotFound();
        if (result != SubmitOrderResult.Submitted)
        {
            TempData["ErrorMessage"] = result == SubmitOrderResult.Empty
                ? "Phiếu chưa có chi tiết, không thể gửi duyệt."
                : "Chỉ phiếu Nháp mới được gửi duyệt.";
            return RedirectToAction(nameof(Index));
        }
        TempData["SuccessMessage"] = "Đã gửi phiếu nhập để duyệt.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Create(CreateImportOrderRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.CreateImportAsync(request, User);
        if (result == CreateOrderResult.Forbidden) return Forbid();
        if (result == CreateOrderResult.DuplicateCode) return BadRequest("Mã phiếu nhập đã tồn tại.");
        if (result != CreateOrderResult.Created) return BadRequest("Thông tin phiếu hoặc nhà cung cấp không hợp lệ.");
        TempData["SuccessMessage"] = "Đã tạo phiếu nhập nháp.";
        return RedirectToAction(nameof(Index));
    }
}
