using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class ImportOrderController(OrderService orders, SupplierService suppliers, ProductService products) : Controller
{
    private async Task<ImportOrderPageViewModel> BuildPageModelAsync()
    {
        Response.Headers.CacheControl = "no-store";
        var model = new ImportOrderPageViewModel
        {
            Orders = await orders.GetImportTotalsAsync(),
            ActiveSuppliers = (await suppliers.GetAllAsync()).Where(s => s.Status == "ACTIVE").ToList(),
            ActiveProducts = (await products.GetAllAsync()).OrderBy(p => p.Status != "ACTIVE").ThenBy(p => p.Name).ToList()
        };
        var draftIds = model.Orders.Where(order => order.Status == "DRAFT").Select(order => order.Id).ToArray();
        model.Drafts = await orders.GetImportDraftsAsync(draftIds);
        var withHistory = await orders.GetDraftIdsWithHistoryAsync(draftIds, isImport: true);
        model.DeletableDraftIds = model.Drafts.Select(order => order.Id).Except(withHistory).ToHashSet();
        return model;
    }

    public async Task<IActionResult> Index() => View(await BuildPageModelAsync());

    [HttpGet]
    public async Task<IActionResult> ProductHistory(int? productId, string? status)
    {
        Response.Headers.CacheControl = "no-store";
        var allProducts = (await products.GetAllAsync())
            .OrderBy(p => p.Status != "ACTIVE")
            .ThenBy(p => p.Name)
            .ToList();

        var normalizedStatus = status?.Trim().ToUpperInvariant() switch
        {
            "DRAFT" or "PENDING" or "APPROVED" or "REJECTED" or "CANCELLED" => status.Trim().ToUpperInvariant(),
            _ => string.Empty
        };

        var model = new ProductImportHistoryViewModel
        {
            Products = allProducts,
            SelectedProductId = productId,
            StatusFilter = normalizedStatus
        };

        if (productId.HasValue)
        {
            if (productId.Value <= 0)
            {
                model.ErrorMessage = "Sản phẩm cần tra cứu không hợp lệ.";
            }
            else
            {
                model.SelectedProduct = allProducts.FirstOrDefault(p => p.Id == productId.Value);
                if (model.SelectedProduct is null)
                {
                    model.ErrorMessage = "Không tìm thấy sản phẩm cần tra cứu.";
                }
                else
                {
                    model.History = await orders.GetProductImportHistoryAsync(productId.Value, normalizedStatus);
                }
            }
        }

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> StatusHistory(int id)
    {
        var (result, history) = await orders.GetStatusHistoryAsync(id, User, true);
        if (result == OrderHistoryResult.Forbidden) return Forbid();
        if (result == OrderHistoryResult.NotFound) return NotFound();

        var model = await BuildPageModelAsync();
        var order = model.Orders.FirstOrDefault(o => o.Id == id);
        model.StatusHistory = new OrderStatusHistoryViewModel
        {
            OrderId = id,
            OrderCode = order?.Code ?? $"#{id}",
            CurrentStatus = order?.Status ?? string.Empty,
            Items = history
        };
        return View("Index", model);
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
        if (!ModelState.IsValid) return await ShowDetailsErrorAsync(id, request, "Thông tin chi tiết không hợp lệ.");
        var result = await orders.AddImportDetailsAsync(id, request, User);
        if (result == AddDetailsResult.Forbidden) return Forbid();
        if (result == AddDetailsResult.NotFound) return NotFound();
        if (result != AddDetailsResult.Added) return await ShowDetailsErrorAsync(id, request, result switch
        {
            AddDetailsResult.NotDraft => "Chỉ được thêm chi tiết vào phiếu Nháp.",
            AddDetailsResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            _ => "Thông tin chi tiết không hợp lệ."
        });
        TempData["SuccessMessage"] = "Đã thêm chi tiết phiếu nhập.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowDetailsErrorAsync(int id, AddImportDetailsRequest request, string error)
    {
        var model = await BuildPageModelAsync();
        if (error.Contains("ngừng kinh doanh"))
        {
            var ids = request.Details.Select(d => d.ProductId).ToHashSet();
            var names = model.ActiveProducts.Where(p => ids.Contains(p.Id) && p.Status != "ACTIVE").Select(p => p.Name).ToList();
            if (names.Count > 0) error = string.Join(", ", names) + " đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        }
        model.FailedOrderId = id;
        model.FailedDetails = request.Details;
        model.DetailsError = error;
        return View("Index", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Update(int id, UpdateImportOrderRequest request)
    {
        if (!ModelState.IsValid) return await ShowUpdateErrorAsync(id);

        var errors = new Dictionary<string, string>();
        var result = await orders.UpdateImportAsync(id, request, User, errors);
        if (result == UpdateOrderResult.Forbidden) return Forbid();
        if (result is UpdateOrderResult.NotDraft or UpdateOrderResult.NotFound)
        {
            TempData["ErrorMessage"] = "Phiếu đã đổi trạng thái hoặc không còn tồn tại.";
            return RedirectToAction(nameof(Index));
        }
        if (result == UpdateOrderResult.Updated)
        {
            TempData["SuccessMessage"] = "Đã cập nhật phiếu nhập Nháp.";
            return RedirectToAction(nameof(Index));
        }

        foreach (var (field, message) in errors)
            ModelState.AddModelError(field, message);
        if (errors.Count == 0)
            ModelState.AddModelError(string.Empty, "Thông tin phiếu hoặc chi tiết không hợp lệ.");
        return await ShowUpdateErrorAsync(id);
    }

    private async Task<IActionResult> ShowUpdateErrorAsync(int id)
    {
        var model = await BuildPageModelAsync();
        if (!model.Drafts.Any(order => order.Id == id))
        {
            TempData["ErrorMessage"] = "Phiếu đã đổi trạng thái hoặc không còn tồn tại.";
            return RedirectToAction(nameof(Index));
        }

        ViewData["RestoreDraftEdit"] = new
        {
            orderId = id,
            values = ModelState.Where(field => field.Value?.AttemptedValue is not null)
                .ToDictionary(field => field.Key, field => field.Value!.AttemptedValue),
            errors = ModelState.Where(field => field.Value?.Errors.Count > 0)
                .ToDictionary(field => field.Key, field => field.Value!.Errors.Select(error =>
                    string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Giá trị không hợp lệ." : error.ErrorMessage).ToArray())
        };
        return View("Index", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await orders.DeleteDraftAsync(id, User, true);
        if (result == DeleteOrderResult.Forbidden) return Forbid();
        TempData[result == DeleteOrderResult.Deleted ? "SuccessMessage" : "ErrorMessage"] =
            result == DeleteOrderResult.Deleted ? "Đã xóa phiếu nhập Nháp."
            : result == DeleteOrderResult.NotFound ? "Phiếu không còn tồn tại."
            : "Chỉ được xóa phiếu Nháp chưa từng gửi duyệt.";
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
