using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class ImportOrderController(OrderService orders, SupplierService suppliers, ProductService products) : Controller
{
    private bool HasFilterBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    private async Task<ImportOrderPageViewModel> BuildPageModelAsync(
        ImportOrderFilterRequest? filter = null, bool hasInvalidFilterInput = false)
    {
        Response.Headers.CacheControl = "no-store";
        var allSuppliers = (await suppliers.GetAllAsync())
            .OrderBy(s => s.Status != "ACTIVE")
            .ThenBy(s => s.Name)
            .ToList();
        var activeProducts = (await products.GetAllAsync())
            .OrderBy(p => p.Status != "ACTIVE")
            .ThenBy(p => p.Name)
            .ToList();

        if (hasInvalidFilterInput)
        {
            var (normalized, _) = OrderFilterPolicy.NormalizeImportFilter(filter);
            return new ImportOrderPageViewModel
            {
                Orders = [],
                ActiveSuppliers = allSuppliers.Where(s => s.Status == "ACTIVE").ToList(),
                FilterSuppliers = allSuppliers,
                ActiveProducts = activeProducts,
                Filter = normalized,
                FilterError = "Điều kiện lọc không hợp lệ. Vui lòng kiểm tra lại ngày hoặc nhà cung cấp."
            };
        }

        var (filteredOrders, appliedFilter, filterError) = await orders.FilterImportOrdersAsync(filter);
        var draftOrders = await orders.GetImportDraftInfosAsync(filteredOrders.Select(o => o.Id).ToList(), User);
        return new ImportOrderPageViewModel
        {
            Orders = filteredOrders,
            DraftOrders = draftOrders,
            ActiveSuppliers = allSuppliers.Where(s => s.Status == "ACTIVE").ToList(),
            FilterSuppliers = allSuppliers,
            ActiveProducts = activeProducts,
            Filter = appliedFilter,
            FilterError = filterError
        };
    }

    public async Task<IActionResult> Index([FromQuery] ImportOrderFilterRequest? filter = null) =>
        View(await BuildPageModelAsync(filter, HasFilterBindingError("FromDate", "ToDate", "SupplierId")));

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        [FromQuery] ImportOrderFilterRequest? filter = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilter = HasFilterBindingError(
            "FromDate", "ToDate", "SupplierId",
            "filter.FromDate", "filter.ToDate", "filter.SupplierId");
        var result = await exports.ExportImportOrdersAsync(User, format, filter, hasInvalidFilter);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            var model = await BuildPageModelAsync(filter, hasInvalidFilter);
            model.FilterError = result.ErrorMessage ?? model.FilterError ?? ExportService.InvalidFormatMessage;
            return View("Index", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> ExportProductHistory(
        [FromServices] ExportService exports,
        string? format = null,
        int? productId = null,
        string? status = null)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidInput = HasFilterBindingError("productId");
        var result = await exports.ExportProductImportHistoryAsync(User, format, productId, status, hasInvalidInput);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = result.Status == ExportOperationStatus.NotFound
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status400BadRequest;
            var allProducts = (await products.GetAllAsync())
                .OrderBy(p => p.Status != "ACTIVE")
                .ThenBy(p => p.Name)
                .ToList();
            var model = new ProductImportHistoryViewModel
            {
                Products = allProducts,
                SelectedProductId = productId,
                SelectedProduct = productId.HasValue ? allProducts.FirstOrDefault(p => p.Id == productId.Value) : null,
                StatusFilter = OrderService.NormalizeStatusFilter(status),
                ErrorMessage = result.ErrorMessage ?? ExportService.InvalidProductMessage
            };
            if (model.SelectedProduct is not null && productId is > 0)
            {
                var (historyResult, history, appliedStatus) = await orders.GetProductImportHistoryAsync(productId.Value, status, User);
                if (historyResult == ProductImportHistoryResult.Found)
                {
                    model.StatusFilter = appliedStatus;
                    model.History = history.ToList();
                }
            }
            return View("ProductHistory", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }

    [HttpGet]
    public async Task<IActionResult> ProductHistory(int? productId, string? status)
    {
        Response.Headers.CacheControl = "no-store";
        var allProducts = (await products.GetAllAsync())
            .OrderBy(p => p.Status != "ACTIVE")
            .ThenBy(p => p.Name)
            .ToList();

        var normalizedStatus = OrderService.NormalizeStatusFilter(status);
        var model = new ProductImportHistoryViewModel
        {
            Products = allProducts,
            SelectedProductId = productId,
            StatusFilter = normalizedStatus
        };

        if (!productId.HasValue) return View(model);

        if (productId.Value <= 0)
        {
            model.ErrorMessage = "Sản phẩm cần tra cứu không hợp lệ.";
            return View(model);
        }

        var (result, history, appliedStatus) = await orders.GetProductImportHistoryAsync(productId.Value, status, User);
        if (result == ProductImportHistoryResult.Forbidden) return Forbid();

        model.StatusFilter = appliedStatus;
        if (result == ProductImportHistoryResult.NotFound)
        {
            model.ErrorMessage = "Không tìm thấy sản phẩm cần tra cứu.";
            return View(model);
        }

        model.SelectedProduct = allProducts.FirstOrDefault(p => p.Id == productId.Value);
        if (model.SelectedProduct is null)
        {
            model.ErrorMessage = "Không tìm thấy sản phẩm cần tra cứu.";
            return View(model);
        }

        model.History = history.ToList();
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Detail(int? id = null)
    {
        Response.Headers.CacheControl = "no-store";
        if (HasFilterBindingError("id") || id is null or <= 0)
            return BadRequest(new { message = "Mã phiếu nhập không hợp lệ." });

        var (result, detail) = await orders.GetOrderDetailAsync(id.Value, User, isImport: true);
        if (result == OrderDetailResult.Forbidden) return Forbid();
        if (result == OrderDetailResult.NotFound || detail is null)
            return NotFound(new { message = "Không tìm thấy phiếu nhập kho." });

        return PartialView("~/Views/Shared/_OrderDetailContent.cshtml", detail);
    }

    [HttpGet]
    public async Task<IActionResult> StatusHistory(int id)
    {
        Response.Headers.CacheControl = "no-store";
        var (result, details) = await orders.GetStatusHistoryDetailsAsync(id, User, true);
        if (result == OrderHistoryResult.Forbidden) return Forbid();

        var model = await BuildPageModelAsync();
        if (result == OrderHistoryResult.NotFound || details is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            model.StatusHistory = new OrderStatusHistoryViewModel
            {
                OrderId = id,
                OrderCode = id > 0 ? $"#{id}" : string.Empty,
                ErrorMessage = "Không tìm thấy phiếu nhập hoặc không thể tải lịch sử trạng thái."
            };
            return View("Index", model);
        }

        model.StatusHistory = new OrderStatusHistoryViewModel
        {
            OrderId = details.OrderId,
            OrderCode = details.OrderCode,
            CurrentStatus = details.CurrentStatus,
            Items = details.Items
        };
        return View("Index", model);
    }

    [HttpGet("[controller]/EditData/{id:int}")]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> EditData(int id)
    {
        Response.Headers.CacheControl = "no-store";
        var draft = await orders.GetImportDraftForEditAsync(id, User);
        if (draft is null) return NotFound(new { message = "Không tìm thấy phiếu nhập." });
        if (!draft.CanModify) return Forbid();
        if (!string.Equals(draft.Status, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Chỉ được sửa phiếu Nháp." });
        return Json(new
        {
            id = draft.OrderId, code = draft.Code, draft.SupplierId, draft.SupplierName,
            draft.CanSubmit, draft.Version,
            orderDate = draft.ImportDate, details = draft.Details
        });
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
        var header = await orders.GetOrderHeaderAsync(id, isImport: true);
        var orderLabel = string.IsNullOrWhiteSpace(header?.Code) ? $"#{id}" : header.Code;
        var message = result switch
        {
            CancelOrderResult.Cancelled => $"Đã hủy phiếu nhập {orderLabel} và hoàn tác tồn kho.",
            CancelOrderResult.NotApproved => $"Chỉ phiếu Đã duyệt mới được hủy ({orderLabel}).",
            CancelOrderResult.InsufficientStock => $"Không thể hủy phiếu nhập {orderLabel} vì tồn kho sau hoàn tác sẽ âm.",
            _ => $"Không tìm thấy tồn kho cho sản phẩm trong phiếu nhập {orderLabel}."
        };
        TempData[result == CancelOrderResult.Cancelled ? "SuccessMessage" : "ErrorMessage"] = message;
        if (result != CancelOrderResult.Cancelled)
        {
            TempData["FailedOrderAction"] = JsonSerializer.Serialize(new FailedOrderActionState(
                "cancel", id, orderLabel, reason ?? string.Empty, message));
        }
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
        var header = await orders.GetOrderHeaderAsync(id, isImport: true);
        var orderLabel = string.IsNullOrWhiteSpace(header?.Code) ? $"#{id}" : header.Code;
        var message = result == RejectOrderResult.Rejected
            ? $"Đã từ chối phiếu nhập {orderLabel}."
            : $"Chỉ phiếu Chờ duyệt mới được từ chối ({orderLabel}).";
        TempData[result == RejectOrderResult.Rejected ? "SuccessMessage" : "ErrorMessage"] = message;
        if (result != RejectOrderResult.Rejected)
        {
            TempData["FailedOrderAction"] = JsonSerializer.Serialize(new FailedOrderActionState(
                "reject", id, orderLabel, reason ?? string.Empty, message));
        }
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
        var header = await orders.GetOrderHeaderAsync(id, isImport: true);
        var orderLabel = string.IsNullOrWhiteSpace(header?.Code) ? $"#{id}" : header.Code;
        TempData[result == ReopenOrderResult.Reopened ? "SuccessMessage" : "ErrorMessage"] =
            result == ReopenOrderResult.Reopened
                ? $"Đã trả phiếu nhập {orderLabel} về Nháp."
                : $"Chỉ phiếu Bị từ chối mới được trả về Nháp ({orderLabel}).";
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
        var header = await orders.GetOrderHeaderAsync(id, isImport: true);
        var orderLabel = string.IsNullOrWhiteSpace(header?.Code) ? $"#{id}" : header.Code;
        TempData[result == ApproveOrderResult.Approved ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            ApproveOrderResult.Approved => $"Đã duyệt phiếu nhập {orderLabel}.",
            ApproveOrderResult.NotPending => $"Chỉ phiếu Chờ duyệt mới được duyệt ({orderLabel}).",
            _ => $"Không thể cập nhật tồn kho cho phiếu nhập {orderLabel}. Phiếu vẫn giữ trạng thái Chờ duyệt."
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
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.UpdateImportAsync(id, request, User);
        if (result == UpdateOrderResult.Forbidden) return Forbid();
        if (result == UpdateOrderResult.NotFound) return NotFound();
        if (result is UpdateOrderResult.Conflict or UpdateOrderResult.NotDraft) return await ShowDraftConflictAsync();
        if (result is UpdateOrderResult.Invalid
            or UpdateOrderResult.SupplierUnavailable
            or UpdateOrderResult.ProductUnavailable
            or UpdateOrderResult.InvalidQuantity
            or UpdateOrderResult.InvalidUnitPrice
            or UpdateOrderResult.ExpiryRequired
            or UpdateOrderResult.InvalidExpiryRange)
        {
            return BadRequest(result switch
            {
                UpdateOrderResult.SupplierUnavailable => "Nhà cung cấp không tồn tại hoặc đã ngừng sử dụng.",
                UpdateOrderResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
                UpdateOrderResult.InvalidQuantity => "Số lượng nhập phải lớn hơn 0.",
                UpdateOrderResult.InvalidUnitPrice => "Đơn giá nhập không được âm.",
                UpdateOrderResult.ExpiryRequired => "Sản phẩm quản lý hạn sử dụng bắt buộc nhập hạn sử dụng (HSD).",
                UpdateOrderResult.InvalidExpiryRange => "Hạn sử dụng (HSD) phải lớn hơn ngày sản xuất (NSX).",
                _ => "Thông tin phiếu nhập hoặc chi tiết không hợp lệ."
            });
        }
        TempData[result == UpdateOrderResult.Updated ? "SuccessMessage" : "ErrorMessage"] =
            result == UpdateOrderResult.Updated
                ? (request.SubmitAfterSave ? "Đã cập nhật và gửi duyệt phiếu nhập." : "Đã cập nhật phiếu nhập Nháp.")
                : "Chỉ được sửa phiếu Nháp.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowDraftConflictAsync()
    {
        if (Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { message = OrderService.DraftConflictMessage });

        Response.StatusCode = StatusCodes.Status409Conflict;
        TempData["ErrorMessage"] = OrderService.DraftConflictMessage;
        return View(nameof(Index), await BuildPageModelAsync());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Delete(int id, [FromForm] string? version)
    {
        var result = await orders.DeleteDraftAsync(id, User, true, version);
        if (result == DeleteOrderResult.Forbidden) return Forbid();
        if (result == DeleteOrderResult.NotFound) return NotFound();
        if (result == DeleteOrderResult.Conflict) return await ShowDraftConflictAsync();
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
            CopyOrderResult.ExpiryRequired => "Phiếu nguồn có sản phẩm hiện yêu cầu hạn sử dụng nhưng chưa có HSD. Hãy tạo phiếu mới và nhập HSD.",
            _ => "Phiếu có sản phẩm đã ngừng kinh doanh hoặc không tồn tại."
        };
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Submit(int id, [FromForm] string? version)
    {
        var result = await orders.SubmitAsync(id, User, true, version);
        if (result == SubmitOrderResult.Forbidden) return Forbid();
        if (result == SubmitOrderResult.NotFound) return NotFound();
        if (result == SubmitOrderResult.Conflict) return await ShowDraftConflictAsync();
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
        if (!ModelState.IsValid)
            return await ShowCreateErrorAsync(request, "Thông tin phiếu nhập hoặc chi tiết sản phẩm không hợp lệ.");

        var result = await orders.CreateImportAsync(request, User);
        if (result == CreateOrderResult.Forbidden) return Forbid();
        if (result is CreateOrderResult.Created or CreateOrderResult.CreatedAndSubmitted)
        {
            TempData["SuccessMessage"] = result == CreateOrderResult.CreatedAndSubmitted
                ? "Đã tạo và gửi duyệt phiếu nhập kho."
                : "Đã tạo phiếu nhập nháp.";
            return RedirectToAction(nameof(Index));
        }

        var errorMessage = result switch
        {
            CreateOrderResult.DuplicateCode => "Mã phiếu nhập đã tồn tại.",
            CreateOrderResult.SupplierUnavailable => "Nhà cung cấp không tồn tại hoặc đã ngừng sử dụng.",
            CreateOrderResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            CreateOrderResult.ExpiryRequired => "Sản phẩm quản lý hạn sử dụng bắt buộc nhập hạn sử dụng (HSD).",
            CreateOrderResult.InvalidExpiryRange => "Hạn sử dụng (HSD) phải lớn hơn ngày sản xuất (NSX).",
            CreateOrderResult.DetailsRequiredForSubmit => "Phiếu cần ít nhất 1 dòng sản phẩm hợp lệ để tạo và gửi duyệt.",
            _ => "Thông tin phiếu nhập hoặc chi tiết sản phẩm không hợp lệ."
        };
        return await ShowCreateErrorAsync(request, errorMessage);
    }

    private async Task<IActionResult> ShowCreateErrorAsync(CreateImportOrderRequest request, string error)
    {
        var model = await BuildPageModelAsync();
        if (error.Contains("ngừng kinh doanh") && request.Details is { Count: > 0 })
        {
            var ids = request.Details.Select(d => d.ProductId).ToHashSet();
            var names = model.ActiveProducts.Where(p => ids.Contains(p.Id) && p.Status != "ACTIVE").Select(p => p.Name).ToList();
            if (names.Count > 0) error = string.Join(", ", names) + " đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        }
        model.FailedCreateOrder = request;
        model.CreateOrderError = error;
        return View("Index", model);
    }
}
