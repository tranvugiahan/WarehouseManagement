using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class ExportOrderController(OrderService orders, ProductService products) : Controller
{
    public async Task<IActionResult> Index([FromQuery] ExportOrderFilterRequest? filter = null) =>
        View(await BuildPageModelAsync(false, filter, HasFilterBindingError("FromDate", "ToDate")));

    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Damaged([FromQuery] ExportOrderFilterRequest? filter = null) =>
        View(await BuildPageModelAsync(true, filter, HasFilterBindingError("FromDate", "ToDate")));

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Export(
        [FromServices] ExportService exports,
        string? format = null,
        [FromQuery] ExportOrderFilterRequest? filter = null) =>
        await HandleOrderExportAsync(exports, format, false, filter);

    [HttpGet]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> ExportDamaged(
        [FromServices] ExportService exports,
        string? format = null,
        [FromQuery] ExportOrderFilterRequest? filter = null) =>
        await HandleOrderExportAsync(exports, format, true, filter);

    private async Task<IActionResult> HandleOrderExportAsync(
        ExportService exports,
        string? format,
        bool isDamaged,
        ExportOrderFilterRequest? filter)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var hasInvalidFilter = HasFilterBindingError("FromDate", "ToDate", "filter.FromDate", "filter.ToDate");
        var result = await exports.ExportExportOrdersAsync(User, format, isDamaged, filter, hasInvalidFilter);
        if (result.Status == ExportOperationStatus.Forbidden)
            return Forbid();

        if (result.Status != ExportOperationStatus.Succeeded || result.File is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            var model = await BuildPageModelAsync(isDamaged, filter, hasInvalidFilter);
            model.FilterError = result.ErrorMessage ?? model.FilterError ?? ExportService.InvalidFormatMessage;
            return View(isDamaged ? "Damaged" : "Index", model);
        }

        return File(result.File.Content, result.File.ContentType, result.File.FileName);
    }

    [HttpGet]
    public async Task<IActionResult> Detail(int? id = null)
    {
        Response.Headers.CacheControl = "no-store";
        if (HasFilterBindingError("id") || id is null or <= 0)
            return BadRequest(new { message = "Mã phiếu xuất không hợp lệ." });

        var (result, detail) = await orders.GetOrderDetailAsync(id.Value, User, isImport: false);
        if (result == OrderDetailResult.Forbidden) return Forbid();
        if (result == OrderDetailResult.NotFound || detail is null)
            return NotFound(new { message = "Không tìm thấy phiếu xuất kho." });

        return PartialView("~/Views/Shared/_OrderDetailContent.cshtml", detail);
    }

    [HttpGet]
    public async Task<IActionResult> StatusHistory(int id, string? source = null)
    {
        Response.Headers.CacheControl = "no-store";
        var isDamagedSource = string.Equals(source, "damaged", StringComparison.OrdinalIgnoreCase);
        if (isDamagedSource && !User.IsInRole("ADMIN") && !User.IsInRole("MANAGER")) return Forbid();

        var (result, details) = await orders.GetStatusHistoryDetailsAsync(id, User, false);
        if (result == OrderHistoryResult.Forbidden) return Forbid();

        if (result == OrderHistoryResult.NotFound || details is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            var notFoundModel = await BuildPageModelAsync(isDamagedSource);
            notFoundModel.StatusHistory = new OrderStatusHistoryViewModel
            {
                OrderId = id,
                OrderCode = id > 0 ? $"#{id}" : string.Empty,
                ErrorMessage = isDamagedSource
                    ? "Không tìm thấy phiếu xuất hủy/hết hạn hoặc không thể tải lịch sử trạng thái."
                    : "Không tìm thấy phiếu xuất hoặc không thể tải lịch sử trạng thái."
            };
            return View(isDamagedSource ? "Damaged" : "Index", notFoundModel);
        }

        var model = await BuildPageModelAsync(details.IsDamaged);
        model.StatusHistory = new OrderStatusHistoryViewModel
        {
            OrderId = details.OrderId,
            OrderCode = details.OrderCode,
            CurrentStatus = details.CurrentStatus,
            Items = details.Items
        };
        return View(details.IsDamaged ? "Damaged" : "Index", model);
    }

    private bool HasFilterBindingError(params string[] keys) =>
        keys.Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);

    private async Task<ExportOrderPageViewModel> BuildPageModelAsync(
        bool isDamaged, ExportOrderFilterRequest? filter = null, bool hasInvalidFilterInput = false)
    {
        Response.Headers.CacheControl = "no-store";
        var activeProducts = (await products.GetAllAsync())
            .OrderBy(p => p.Status != "ACTIVE")
            .ThenBy(p => p.Name)
            .ToList();
        var productStocks = activeProducts
            .Where(p => p.Inventory is not null)
            .ToDictionary(p => p.Id, p => p.Inventory!.Quantity);
        var availableDestinations = isDamaged ? [] : await orders.GetDeliveryDestinationsAsync();

        if (hasInvalidFilterInput)
        {
            var scope = isDamaged ? ExportOrderFilterScope.DamagedOnly : ExportOrderFilterScope.DeliveryOnly;
            var (normalized, _) = OrderFilterPolicy.NormalizeExportFilter(filter, scope);
            return new ExportOrderPageViewModel
            {
                Orders = [],
                ActiveProducts = activeProducts,
                ProductStocks = productStocks,
                AvailableDestinations = availableDestinations,
                Filter = normalized,
                FilterError = "Điều kiện lọc không hợp lệ. Vui lòng kiểm tra lại định dạng ngày.",
                IsDamaged = isDamaged
            };
        }

        var (filteredOrders, appliedFilter, filterError) = await orders.FilterExportOrdersAsync(isDamaged, filter);
        var draftOrders = await orders.GetExportDraftInfosAsync(filteredOrders.Select(o => o.Id).ToList(), User);
        return new ExportOrderPageViewModel
        {
            Orders = filteredOrders,
            DraftOrders = draftOrders,
            ActiveProducts = activeProducts,
            ProductStocks = productStocks,
            AvailableDestinations = availableDestinations,
            Filter = appliedFilter,
            FilterError = filterError,
            IsDamaged = isDamaged
        };
    }

    private async Task<(bool IsDamaged, string? Code)> GetOrderScreenInfoAsync(int id)
    {
        var header = await orders.GetOrderHeaderAsync(id, isImport: false);
        return header is null ? (false, null) : (header.IsDamaged, header.Code);
    }

    private async Task<IActionResult> RedirectToOrderScreenAsync(int id)
    {
        var (isDamaged, _) = await GetOrderScreenInfoAsync(id);
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpGet("[controller]/EditData/{id:int}")]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> EditData(int id)
    {
        Response.Headers.CacheControl = "no-store";
        var draft = await orders.GetExportDraftForEditAsync(id, User);
        if (draft is null) return NotFound(new { message = "Không tìm thấy phiếu xuất." });
        if (!draft.CanModify) return Forbid();
        if (!string.Equals(draft.Status, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Chỉ được sửa phiếu Nháp." });
        return Json(new
        {
            id = draft.OrderId, code = draft.Code, draft.Type, draft.Destination, draft.Reason,
            draft.CanSubmit, draft.Version,
            orderDate = draft.ExportDate,
            details = draft.Details.Select(d => new
            {
                d.Id, d.ProductId, d.ProductSku, d.ProductName, hasExpiry = false, d.Quantity, d.UnitPrice,
                d.AvailableStock, manufacturingDate = (DateOnly?)null, expiryDate = (DateOnly?)null
            })
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await orders.CancelAsync(id, reason, User, false);
        if (result == CancelOrderResult.Forbidden) return Forbid();
        if (result == CancelOrderResult.NotFound) return NotFound();
        if (result == CancelOrderResult.InvalidReason) return BadRequest("Lý do hủy là bắt buộc và không quá 500 ký tự.");
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var orderLabel = string.IsNullOrWhiteSpace(code) ? $"#{id}" : code;
        var message = result switch
        {
            CancelOrderResult.Cancelled => $"Đã hủy phiếu xuất {orderLabel} và hoàn tác tồn kho.",
            CancelOrderResult.NotApproved => $"Chỉ phiếu Đã duyệt mới được hủy ({orderLabel}).",
            CancelOrderResult.InsufficientStock => $"Không thể hủy phiếu xuất {orderLabel} vì tồn kho sau hoàn tác sẽ âm.",
            _ => $"Không tìm thấy tồn kho cho sản phẩm trong phiếu xuất {orderLabel}."
        };
        TempData[result == CancelOrderResult.Cancelled ? "SuccessMessage" : "ErrorMessage"] = message;
        if (result != CancelOrderResult.Cancelled)
        {
            TempData["FailedOrderAction"] = JsonSerializer.Serialize(new FailedOrderActionState(
                "cancel", id, orderLabel, reason ?? string.Empty, message));
        }
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var result = await orders.RejectAsync(id, reason, User, false);
        if (result == RejectOrderResult.Forbidden) return Forbid();
        if (result == RejectOrderResult.NotFound) return NotFound();
        if (result == RejectOrderResult.InvalidReason) return BadRequest("Lý do từ chối là bắt buộc và không quá 500 ký tự.");
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var orderLabel = string.IsNullOrWhiteSpace(code) ? $"#{id}" : code;
        var message = result == RejectOrderResult.Rejected
            ? $"Đã từ chối phiếu xuất {orderLabel}."
            : $"Chỉ phiếu Chờ duyệt mới được từ chối ({orderLabel}).";
        TempData[result == RejectOrderResult.Rejected ? "SuccessMessage" : "ErrorMessage"] = message;
        if (result != RejectOrderResult.Rejected)
        {
            TempData["FailedOrderAction"] = JsonSerializer.Serialize(new FailedOrderActionState(
                "reject", id, orderLabel, reason ?? string.Empty, message));
        }
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Reopen(int id)
    {
        var result = await orders.ReopenAsync(id, User, false);
        if (result == ReopenOrderResult.Forbidden) return Forbid();
        if (result == ReopenOrderResult.NotFound) return NotFound();
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var orderLabel = string.IsNullOrWhiteSpace(code) ? $"#{id}" : code;
        TempData[result == ReopenOrderResult.Reopened ? "SuccessMessage" : "ErrorMessage"] =
            result == ReopenOrderResult.Reopened
                ? $"Đã trả phiếu xuất {orderLabel} về Nháp."
                : $"Chỉ phiếu Bị từ chối mới được trả về Nháp ({orderLabel}).";
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER")]
    public async Task<IActionResult> Approve(int id)
    {
        var result = await orders.ApproveAsync(id, User, false);
        if (result == ApproveOrderResult.Forbidden) return Forbid();
        if (result == ApproveOrderResult.NotFound) return NotFound();
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var orderLabel = string.IsNullOrWhiteSpace(code) ? $"#{id}" : code;
        TempData[result == ApproveOrderResult.Approved ? "SuccessMessage" : "ErrorMessage"] = result switch
        {
            ApproveOrderResult.Approved => $"Đã duyệt phiếu xuất {orderLabel}.",
            ApproveOrderResult.InvalidType => $"Loại phiếu xuất {orderLabel} không hợp lệ để duyệt.",
            ApproveOrderResult.NotPending => $"Chỉ phiếu Chờ duyệt mới được duyệt ({orderLabel}).",
            ApproveOrderResult.InsufficientStock => $"Không đủ tồn kho khả dụng để duyệt phiếu xuất {orderLabel}. Phiếu vẫn giữ trạng thái Chờ duyệt.",
            _ => $"Chưa có dữ liệu tồn kho cho sản phẩm trong phiếu xuất {orderLabel}. Phiếu vẫn giữ trạng thái Chờ duyệt."
        };
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> AddDetails(int id, AddExportDetailsRequest request)
    {
        if (!ModelState.IsValid) return await ShowDetailsErrorAsync(id, request, "Thông tin chi tiết không hợp lệ.");
        var result = await orders.AddExportDetailsAsync(id, request, User);
        if (result == AddDetailsResult.Forbidden) return Forbid();
        if (result == AddDetailsResult.NotFound) return NotFound();
        if (result != AddDetailsResult.Added) return await ShowDetailsErrorAsync(id, request, result switch
        {
            AddDetailsResult.NotDraft => "Chỉ được thêm chi tiết vào phiếu Nháp.",
            AddDetailsResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            AddDetailsResult.InsufficientStock => "Không đủ tồn kho khả dụng cho tổng số lượng xuất đã nhập.",
            _ => "Thông tin chi tiết không hợp lệ."
        });
        TempData["SuccessMessage"] = "Đã thêm chi tiết phiếu xuất.";
        return await RedirectToOrderScreenAsync(id);
    }

    private async Task<IActionResult> ShowDetailsErrorAsync(int id, AddExportDetailsRequest? request, string error)
    {
        var access = await orders.GetStatusHistoryAsync(id, User, false);
        if (access.Result == OrderHistoryResult.Forbidden) return Forbid();
        if (access.Result == OrderHistoryResult.NotFound) return NotFound();
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var model = await BuildPageModelAsync(isDamaged);
        var details = request?.Details ?? [];
        if (error.Contains("ngừng kinh doanh"))
        {
            var ids = details.Select(d => d.ProductId).ToHashSet();
            var names = model.ActiveProducts.Where(p => ids.Contains(p.Id) && p.Status != "ACTIVE").Select(p => p.Name).ToList();
            if (names.Count > 0) error = string.Join(", ", names) + " đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        }
        model.FailedOrderId = id;
        model.FailedOrderCode = code ?? model.Orders.FirstOrDefault(o => o.Id == id)?.Code;
        model.FailedDetails = details;
        model.DetailsError = error;
        return View(isDamaged ? "Damaged" : "Index", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Update(int id, UpdateExportOrderRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await orders.UpdateExportAsync(id, request, User);
        if (result == UpdateOrderResult.Forbidden) return Forbid();
        if (result == UpdateOrderResult.NotFound) return NotFound();
        if (result is UpdateOrderResult.Conflict or UpdateOrderResult.NotDraft) return await ShowDraftConflictAsync(id);
        if (result is UpdateOrderResult.Invalid
            or UpdateOrderResult.InvalidQuantity
            or UpdateOrderResult.InvalidUnitPrice
            or UpdateOrderResult.DestinationRequired
            or UpdateOrderResult.ReasonRequired
            or UpdateOrderResult.ProductUnavailable
            or UpdateOrderResult.InsufficientStock)
        {
            return BadRequest(result switch
            {
                UpdateOrderResult.InvalidQuantity => "Số lượng xuất phải lớn hơn 0.",
                UpdateOrderResult.InvalidUnitPrice => "Đơn giá xuất không được âm.",
                UpdateOrderResult.DestinationRequired => "Nơi nhận hàng là bắt buộc đối với phiếu xuất giao hàng.",
                UpdateOrderResult.ReasonRequired => "Lý do xuất hủy/hết hạn là bắt buộc.",
                UpdateOrderResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
                UpdateOrderResult.InsufficientStock => "Số lượng xuất vượt quá tồn kho khả dụng.",
                _ => "Thông tin phiếu xuất hoặc chi tiết không hợp lệ."
            });
        }
        TempData[result == UpdateOrderResult.Updated ? "SuccessMessage" : "ErrorMessage"] =
            result == UpdateOrderResult.Updated
                ? (request.SubmitAfterSave ? "Đã cập nhật và gửi duyệt phiếu xuất." : "Đã cập nhật phiếu xuất Nháp.")
                : "Chỉ được sửa phiếu Nháp.";
        return await RedirectToOrderScreenAsync(id);
    }

    private async Task<IActionResult> ShowDraftConflictAsync(int id)
    {
        if (Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
            return Conflict(new { message = OrderService.DraftConflictMessage });

        var (isDamaged, _) = await GetOrderScreenInfoAsync(id);
        Response.StatusCode = StatusCodes.Status409Conflict;
        TempData["ErrorMessage"] = OrderService.DraftConflictMessage;
        return View(isDamaged ? nameof(Damaged) : nameof(Index), await BuildPageModelAsync(isDamaged));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Delete(int id, [FromForm] string? version)
    {
        var (isDamaged, _) = await GetOrderScreenInfoAsync(id);
        var result = await orders.DeleteDraftAsync(id, User, false, version);
        if (result == DeleteOrderResult.Forbidden) return Forbid();
        if (result == DeleteOrderResult.NotFound) return NotFound();
        if (result == DeleteOrderResult.Conflict) return await ShowDraftConflictAsync(id);
        TempData[result == DeleteOrderResult.Deleted ? "SuccessMessage" : "ErrorMessage"] =
            result == DeleteOrderResult.Deleted ? "Đã xóa phiếu xuất Nháp." : "Chỉ được xóa phiếu Nháp chưa từng gửi duyệt.";
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Copy(int id)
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
        return await RedirectToOrderScreenAsync(id);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Submit(int id, [FromForm] string? version)
    {
        var result = await orders.SubmitAsync(id, User, false, version);
        if (result == SubmitOrderResult.Forbidden) return Forbid();
        if (result == SubmitOrderResult.NotFound) return NotFound();
        if (result == SubmitOrderResult.Conflict) return await ShowDraftConflictAsync(id);
        var (isDamaged, code) = await GetOrderScreenInfoAsync(id);
        var orderLabel = string.IsNullOrWhiteSpace(code) ? $"#{id}" : code;
        if (result != SubmitOrderResult.Submitted)
        {
            TempData["ErrorMessage"] = result switch
            {
                SubmitOrderResult.Empty => $"Phiếu xuất {orderLabel} chưa có chi tiết, không thể gửi duyệt. Phiếu vẫn giữ trạng thái Nháp.",
                SubmitOrderResult.InsufficientStock => $"Không đủ tồn kho khả dụng để gửi duyệt phiếu xuất {orderLabel}. Phiếu vẫn giữ trạng thái Nháp.",
                _ => $"Chỉ phiếu Nháp mới được gửi duyệt ({orderLabel})."
            };
            return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
        }
        TempData["SuccessMessage"] = $"Đã gửi duyệt phiếu xuất {orderLabel}.";
        return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "ADMIN,MANAGER,EMPLOYEE")]
    public async Task<IActionResult> Create(CreateExportOrderRequest request)
    {
        var isDamaged = !string.Equals(request.Type?.Trim(), "DELIVERY", StringComparison.OrdinalIgnoreCase);
        if (isDamaged && !User.IsInRole("ADMIN") && !User.IsInRole("MANAGER"))
            return Forbid();

        if (!ModelState.IsValid)
            return await ShowCreateErrorAsync(isDamaged, request, "Thông tin phiếu xuất hoặc chi tiết sản phẩm không hợp lệ.");

        var result = await orders.CreateExportAsync(request, User);
        if (result == CreateOrderResult.Forbidden) return Forbid();
        if (result is CreateOrderResult.Created or CreateOrderResult.CreatedAndSubmitted)
        {
            TempData["SuccessMessage"] = result == CreateOrderResult.CreatedAndSubmitted
                ? (isDamaged ? "Đã tạo và gửi duyệt phiếu xuất hủy/hết hạn." : "Đã tạo và gửi duyệt phiếu xuất kho.")
                : (isDamaged ? "Đã tạo phiếu xuất hủy/hết hạn nháp." : "Đã tạo phiếu xuất nháp.");
            return RedirectToAction(isDamaged ? nameof(Damaged) : nameof(Index));
        }

        var errorMessage = result switch
        {
            CreateOrderResult.DuplicateCode => "Mã phiếu xuất đã tồn tại.",
            CreateOrderResult.ProductUnavailable => "Sản phẩm không tồn tại hoặc đã ngừng kinh doanh.",
            CreateOrderResult.InsufficientStock => "Không đủ tồn kho khả dụng cho tổng số lượng xuất đã nhập.",
            CreateOrderResult.PriceNotAllowed => "Chỉ Admin hoặc Quản lý kho mới được sửa đơn giá xuất khác giá mặc định.",
            CreateOrderResult.DetailsRequiredForSubmit => "Phiếu cần ít nhất 1 dòng sản phẩm hợp lệ để tạo và gửi duyệt.",
            _ => "Thông tin phiếu xuất hoặc chi tiết sản phẩm không hợp lệ."
        };
        return await ShowCreateErrorAsync(isDamaged, request, errorMessage);
    }

    private async Task<IActionResult> ShowCreateErrorAsync(bool isDamaged, CreateExportOrderRequest request, string error)
    {
        var model = await BuildPageModelAsync(isDamaged);
        if (error.Contains("ngừng kinh doanh") && request.Details is { Count: > 0 })
        {
            var ids = request.Details.Select(d => d.ProductId).ToHashSet();
            var names = model.ActiveProducts.Where(p => ids.Contains(p.Id) && p.Status != "ACTIVE").Select(p => p.Name).ToList();
            if (names.Count > 0) error = string.Join(", ", names) + " đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        }
        model.FailedCreateOrder = request;
        model.CreateOrderError = error;
        return View(isDamaged ? "Damaged" : "Index", model);
    }
}
