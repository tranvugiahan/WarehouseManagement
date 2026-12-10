using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class ExportOrderController(OrderService orders, ProductService products) : Controller
{
    public async Task<IActionResult> Index() => View(await BuildPageModelAsync(false));

    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Damaged() => View(await BuildPageModelAsync(true));

    private async Task<ExportOrderPageViewModel> BuildPageModelAsync(bool isDamaged)
    {
        Response.Headers.CacheControl = "no-store";
        return new ExportOrderPageViewModel
        {
            Orders = await orders.GetExportTotalsAsync(isDamaged),
            ActiveProducts = (await products.GetAllAsync()).OrderBy(p => p.Status != "ACTIVE").ThenBy(p => p.Name).ToList(),
            IsDamaged = isDamaged
        };
    }

    private IActionResult RedirectBack(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await orders.CancelAsync(id, reason, User, false);
        if (result == CancelOrderResult.Forbidden) return Forbid();
        if (result == CancelOrderResult.NotFound) return NotFound();
        if (result == CancelOrderResult.InvalidReason) return BadRequest("Lý do hủy là bắt buộc và không quá 500 ký tự.");
        TempData[result == CancelOrderResult.Cancelled ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            CancelOrderResult.Cancelled => "Đã hủy phiếu xuất và hoàn tác tồn kho.",
            CancelOrderResult.NotApproved => "Chỉ phiếu Đã duyệt mới được hủy.",
            CancelOrderResult.InsufficientStock => "Không thể hủy vì tồn kho sau hoàn tác sẽ âm.",
            _ => "Không tìm thấy tồn kho cho sản phẩm trong phiếu."
        };
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Reject(int id, string? reason, string? returnUrl = null)
    {
        var result = await orders.RejectAsync(id, reason, User, false);
        if (result == RejectOrderResult.Forbidden) return Forbid();
        if (result == RejectOrderResult.NotFound) return NotFound();
        if (result == RejectOrderResult.InvalidReason) return BadRequest("Lý do từ chối là bắt buộc và không quá 500 ký tự.");
        TempData[result == RejectOrderResult.Rejected ? "SuccessMessage" : "ErrorMessage"] =
            result == RejectOrderResult.Rejected ? "Đã từ chối phiếu xuất." : "Chỉ phiếu Chờ duyệt mới được từ chối.";
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Reopen(int id, string? returnUrl = null)
    {
        var result = await orders.ReopenAsync(id, User, false);
        if (result == ReopenOrderResult.Forbidden) return Forbid();
        if (result == ReopenOrderResult.NotFound) return NotFound();
        TempData[result == ReopenOrderResult.Reopened ? "SuccessMessage" : "ErrorMessage"] =
            result == ReopenOrderResult.Reopened ? "Đã trả phiếu xuất về Nháp." : "Chỉ phiếu Bị từ chối mới được trả về Nháp.";
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Approve(int id, string? returnUrl = null)
    {
        var result = await orders.ApproveAsync(id, User, false);
        if (result == ApproveOrderResult.Forbidden) return Forbid();
        if (result == ApproveOrderResult.NotFound) return NotFound();
        TempData[result == ApproveOrderResult.Approved ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            ApproveOrderResult.Approved => "Đã duyệt phiếu xuất.",
            ApproveOrderResult.NotPending => "Chỉ phiếu Chờ duyệt mới được duyệt.",
            ApproveOrderResult.InsufficientStock => "Không đủ tồn kho để duyệt phiếu xuất.",
            _ => "Không tìm thấy tồn kho cho sản phẩm trong phiếu."
        };
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> AddDetails(int id, AddExportDetailsRequest request, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return await ShowDetailsErrorAsync(id, request, "Thông tin chi tiết không hợp lệ.");
        var result = await orders.AddExportDetailsAsync(id, request, User);
        if (result == AddDetailsResult.Forbidden) return Forbid();
        if (result == AddDetailsResult.NotFound) return NotFound();
        if (result != AddDetailsResult.Added) return await ShowDetailsErrorAsync(id, request, result switch
        {
            AddDetailsResult.NotDraft => "Chỉ được thêm chi tiết vào phiếu Nháp.",
            AddDetailsResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            AddDetailsResult.InsufficientStock => "Số lượng xuất vượt quá tồn kho khả dụng.",
            _ => "Thông tin chi tiết không hợp lệ."
        });
        TempData["SuccessMessage"] = "Đã thêm chi tiết phiếu xuất.";
        return RedirectBack(returnUrl);
    }

    private async Task<IActionResult> ShowDetailsErrorAsync(int id, AddExportDetailsRequest request, string error)
    {
        var access = await orders.GetStatusHistoryAsync(id, User, false);
        if (access.Result == OrderHistoryResult.Forbidden) return Forbid();
        if (access.Result == OrderHistoryResult.NotFound) return NotFound();
        var isDamaged = (await orders.GetExportTotalsAsync(true)).Any(order => order.Id == id);
        var model = await BuildPageModelAsync(isDamaged);
        if (error.Contains("ngừng kinh doanh"))
        {
            var ids = request.Details.Select(d => d.ProductId).ToHashSet();
            var names = model.ActiveProducts.Where(p => ids.Contains(p.Id) && p.Status != "ACTIVE").Select(p => p.Name).ToList();
            if (names.Count > 0) error = string.Join(", ", names) + " đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        }
        model.FailedOrderId = id;
        model.FailedDetails = request.Details;
        model.DetailsError = error;
        return View(isDamaged ? "Damaged" : "Index", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Update(int id, UpdateExportOrderRequest request, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.UpdateExportAsync(id, request, User);
        if (result == UpdateOrderResult.Forbidden) return Forbid();
        if (result == UpdateOrderResult.NotFound) return NotFound();
        if (result == UpdateOrderResult.Invalid) return BadRequest("Thông tin phiếu hoặc chi tiết không hợp lệ.");
        if (result == UpdateOrderResult.ProductUnavailable) return BadRequest("Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.");
        if (result == UpdateOrderResult.InsufficientStock) return BadRequest("Số lượng xuất vượt quá tồn kho khả dụng.");
        TempData[result == UpdateOrderResult.Updated ? "SuccessMessage" : "ErrorMessage"] =
            result == UpdateOrderResult.Updated ? "Đã cập nhật phiếu xuất Nháp." : "Chỉ được sửa phiếu Nháp.";
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Delete(int id, string? returnUrl = null)
    {
        var result = await orders.DeleteDraftAsync(id, User, false);
        if (result == DeleteOrderResult.Forbidden) return Forbid();
        if (result == DeleteOrderResult.NotFound) return NotFound();
        TempData[result == DeleteOrderResult.Deleted ? "SuccessMessage" : "ErrorMessage"] =
            result == DeleteOrderResult.Deleted ? "Đã xóa phiếu xuất Nháp." : "Chỉ được xóa phiếu Nháp chưa từng gửi duyệt.";
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Copy(int id, string? returnUrl = null)
    {
        var result = await orders.CopyAsync(id, User, false);
        if (result == CopyOrderResult.Forbidden) return Forbid();
        if (result == CopyOrderResult.NotFound) return NotFound();
        TempData[result == CopyOrderResult.Created ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            CopyOrderResult.Created => "Đã sao chép phiếu xuất thành phiếu Nháp mới.",
            CopyOrderResult.PriceNotAllowed => "Đơn giá trong phiếu nguồn khác giá hiện tại; chỉ Admin hoặc Manager được sao chép.",
            CopyOrderResult.InsufficientStock => "Số lượng xuất vượt quá tồn kho khả dụng.",
            _ => "Phiếu có sản phẩm đã ngừng kinh doanh hoặc không tồn tại."
        };
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Submit(int id, string? returnUrl = null)
    {
        var result = await orders.SubmitAsync(id, User, false);
        if (result == SubmitOrderResult.Forbidden) return Forbid();
        if (result == SubmitOrderResult.NotFound) return NotFound();
        if (result != SubmitOrderResult.Submitted)
        {
            TempData["ErrorMessage"] = result switch
            {
                SubmitOrderResult.Empty => "Phiếu chưa có chi tiết, không thể gửi duyệt.",
                SubmitOrderResult.InsufficientStock => "Số lượng xuất vượt quá tồn kho khả dụng.",
                _ => "Chỉ phiếu Nháp mới được gửi duyệt."
            };
            return RedirectBack(returnUrl);
        }
        TempData["SuccessMessage"] = "Đã gửi phiếu xuất để duyệt.";
        return RedirectBack(returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Create(CreateExportOrderRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.CreateExportAsync(request, User);
        if (result == CreateOrderResult.Forbidden) return Forbid();
        if (result != CreateOrderResult.Created) return BadRequest("Thông tin phiếu xuất không hợp lệ.");
        TempData["SuccessMessage"] = "Đã tạo phiếu xuất nháp.";
        return RedirectToAction(request.Type.Trim().Equals("DELIVERY", StringComparison.OrdinalIgnoreCase) ? nameof(Index) : nameof(Damaged));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> CreateDraft(CreateExportDraftRequest request, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.CreateExportDraftAsync(request, User);
        if (result == CreateDraftOrderResult.Forbidden) return Forbid();
        if (result != CreateDraftOrderResult.Created)
        {
            return BadRequest(result switch
            {
                CreateDraftOrderResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
                CreateDraftOrderResult.InsufficientStock => "Số lượng xuất vượt quá tồn kho khả dụng.",
                _ => "Thông tin phiếu xuất hoặc chi tiết sản phẩm không hợp lệ."
            });
        }
        TempData["SuccessMessage"] = "Đã tạo phiếu xuất nháp.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return RedirectToAction(request.Type.Trim().Equals("DELIVERY", StringComparison.OrdinalIgnoreCase) ? nameof(Index) : nameof(Damaged));
    }
}