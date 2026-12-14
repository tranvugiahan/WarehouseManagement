using System.Security.Claims;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum CreateOrderResult
{
    Created,
    CreatedAndSubmitted,
    Forbidden,
    Invalid,
    SupplierUnavailable,
    DuplicateCode,
    ProductUnavailable,
    ExpiryRequired,
    InvalidExpiryRange,
    InsufficientStock,
    DetailsRequiredForSubmit,
    PriceNotAllowed
}
public enum OrderDetailResult { Found, Forbidden, NotFound }
public enum SubmitOrderResult { Submitted, Forbidden, NotFound, NotDraft, Empty, InsufficientStock, Conflict }
public enum CopyOrderResult { Created, Forbidden, NotFound, SupplierUnavailable, ProductUnavailable, PriceNotAllowed, InsufficientStock, ExpiryRequired }
public enum DeleteOrderResult { Deleted, Forbidden, NotFound, NotDeletable, Conflict }
public enum UpdateOrderResult
{
    Updated,
    Forbidden,
    NotFound,
    NotDraft,
    Invalid,
    SupplierUnavailable,
    InvalidQuantity,
    InvalidUnitPrice,
    ExpiryRequired,
    InvalidExpiryRange,
    DestinationRequired,
    ReasonRequired,
    ProductUnavailable,
    InsufficientStock,
    Conflict
}
public enum AddDetailsResult { Added, Forbidden, NotFound, NotDraft, Invalid, ProductUnavailable, InsufficientStock }
public enum ApproveOrderResult { Approved, Forbidden, NotFound, InvalidType, NotPending, InsufficientStock, InventoryUnavailable }
public enum ReopenOrderResult { Reopened, Forbidden, NotFound, NotRejected }
public enum RejectOrderResult { Rejected, Forbidden, NotFound, NotPending, InvalidReason }
public enum CancelOrderResult { Cancelled, Forbidden, NotFound, NotApproved, InvalidReason, InsufficientStock, InventoryUnavailable }
public enum OrderHistoryResult { Found, Forbidden, NotFound }
public sealed record OrderStatusHistoryDetails(
    int OrderId,
    string OrderCode,
    string CurrentStatus,
    bool IsDamaged,
    string DocumentType,
    IReadOnlyList<StatusHistory> Items);
public enum ProductImportHistoryResult { Found, Forbidden, NotFound }
public enum ExportHistoryResult { Found, Forbidden, InvalidRange }

public interface IOrderStore
{
    Task<OrderHistoryHeader?> GetOrderHistoryHeaderAsync(int id, bool isImport);
    Task<OrderDetailViewModel?> GetOrderDetailAsync(int id, bool isImport);
    Task<List<StatusHistory>> GetStatusHistoryAsync(int id, bool isImport);
    Task<List<VImportOrderTotal>> GetImportTotalsAsync(ImportOrderFilterRequest? filter = null);
    Task<Dictionary<int, ImportOrderDraftInfo>> GetImportDraftInfosAsync(IReadOnlyCollection<int> orderIds);
    Task<ImportOrderDraftInfo?> GetImportDraftForEditAsync(int id);
    Task<bool> ProductExistsAsync(int productId);
    Task<List<ProductImportHistoryItem>> GetProductImportHistoryAsync(int productId, string? status = null);
    Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged, ExportOrderFilterRequest? filter = null);
    Task<List<VExportOrderTotal>> GetExportTotalsAsync(ExportOrderFilterScope scope, ExportOrderFilterRequest? filter = null);
    Task<Dictionary<int, ExportOrderDraftInfo>> GetExportDraftInfosAsync(IReadOnlyCollection<int> orderIds);
    Task<ExportOrderDraftInfo?> GetExportDraftForEditAsync(int id);
    Task<List<string>> GetDeliveryDestinationsAsync();
    Task<bool> SupplierIsActiveAsync(int id);
    Task<string?> CreateEntryAsync(OrderEntryRequest request, int userId, bool isImport);
    Task<bool> CreateImportAsync(ImportOrder order);
    Task<CreateOrderResult> CreateImportWithDetailsAsync(ImportOrder order, List<AddImportDetailRequest> details, bool submitAfterCreate);
    Task<bool> CreateExportAsync(ExportOrder order);
    Task<CreateOrderResult> CreateExportWithDetailsAsync(ExportOrder order, List<AddExportDetailRequest> details, bool canManage, bool submitAfterCreate);
    Task<CopyOrderResult> CopyAsync(int id, int userId, bool isImport, bool canManage);
    Task<AddDetailsResult> AddImportDetailsAsync(int id, List<AddImportDetailRequest> lines, bool canManage, int userId);
    Task<AddDetailsResult> AddExportDetailsAsync(int id, List<AddExportDetailRequest> lines, bool canManage, int userId);
    Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest request, bool canManage, int userId);
    Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest request, bool canManage, int userId);
    Task<DeleteOrderResult> DeleteDraftAsync(int id, bool isImport, bool canManage, int userId, string? version);
    Task<SubmitOrderResult> SubmitAsync(int id, int userId, bool isImport, bool canManage, string? version);
    Task<RejectOrderResult> RejectAsync(int id, int userId, bool isImport, string reason);
    Task<ReopenOrderResult> ReopenAsync(int id, int userId, bool isImport, bool canManage);
    Task<CancelOrderResult> CancelAsync(int id, int userId, bool isImport, string reason);
    Task<ApproveOrderResult> ApproveAsync(int id, int userId, bool isImport);
}

public sealed class OrderService(IOrderStore orders)
{
    public const string DraftConflictMessage =
        "Phiếu nháp đã thay đổi hoặc phiên sửa đã cũ. Vui lòng mở lại phiếu để xem dữ liệu mới nhất trước khi sửa.";
    public async Task<string?> CreateEntryAsync(OrderEntryRequest request, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId)) return "Bạn không có quyền tạo phiếu.";
        if (request.ProductId <= 0 || request.Quantity <= 0 ||
            (isImport && (request.SupplierId <= 0 || request.UnitPrice is null or < 0 or > 9999999999999.99m)) ||
            (!isImport && (string.IsNullOrWhiteSpace(request.Code) || request.Code.Trim().Length > 30 ||
                request.ExportDate is null || string.IsNullOrWhiteSpace(request.Destination) || request.Destination.Trim().Length > 255)))
            return "Vui lòng kiểm tra sản phẩm, số lượng và thông tin phiếu.";
        return await orders.CreateEntryAsync(request, userId, isImport);
    }
    public async Task<(OrderHistoryResult Result, IReadOnlyList<StatusHistory> History)> GetStatusHistoryAsync(
        int id, ClaimsPrincipal user, bool isImport)
    {
        var (result, details) = await GetStatusHistoryDetailsAsync(id, user, isImport);
        return (result, details?.Items ?? []);
    }

    public async Task<(OrderHistoryResult Result, OrderStatusHistoryDetails? Details)> GetStatusHistoryDetailsAsync(
        int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out _)) return (OrderHistoryResult.Forbidden, null);
        if (id <= 0) return (OrderHistoryResult.NotFound, null);

        var header = await orders.GetOrderHistoryHeaderAsync(id, isImport);
        if (header is null) return (OrderHistoryResult.NotFound, null);
        if (header.Restricted && !user.IsInRole("ADMIN") && !user.IsInRole("MANAGER"))
            return (OrderHistoryResult.Forbidden, null);

        var items = await orders.GetStatusHistoryAsync(id, isImport);
        var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
        return (OrderHistoryResult.Found, new OrderStatusHistoryDetails(
            header.OrderId, header.Code, header.Status, header.IsDamaged, documentType, items));
    }

    public async Task<(OrderDetailResult Result, OrderDetailViewModel? Detail)> GetOrderDetailAsync(
        int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId)) return (OrderDetailResult.Forbidden, null);
        if (id <= 0) return (OrderDetailResult.NotFound, null);

        var detail = await orders.GetOrderDetailAsync(id, isImport);
        if (detail is null) return (OrderDetailResult.NotFound, null);

        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        if (detail.IsDamaged && !canManage)
            return (OrderDetailResult.Forbidden, null);

        detail.CanManage = canManage;
        detail.CanModify = OrderAccessPolicy.CanModify(detail.CreatedBy, userId, canManage, detail.IsDamaged);
        detail.CanSubmit = OrderAccessPolicy.CanSubmit(detail.CreatedBy, userId, canManage, detail.IsDamaged);
        detail.CanDelete = detail.CanModify && OrderStatus.CanDeleteDraft(detail.Status, detail.HasSubmissionHistory);
        detail.CanReopen = detail.CanModify && OrderStatus.CanTransition(detail.Status, OrderStatus.Draft);
        detail.CanCopy = !detail.IsDamaged || canManage;
        return (OrderDetailResult.Found, detail);
    }

    public Task<OrderHistoryHeader?> GetOrderHistoryHeaderAsync(int id, bool isImport) =>
        id <= 0 ? Task.FromResult<OrderHistoryHeader?>(null) : orders.GetOrderHistoryHeaderAsync(id, isImport);

    public Task<List<VImportOrderTotal>> GetImportTotalsAsync() => orders.GetImportTotalsAsync();

    public async Task<Dictionary<int, ImportOrderDraftInfo>> GetImportDraftInfosAsync(IReadOnlyCollection<int> orderIds, ClaimsPrincipal user)
    {
        if (orderIds.Count == 0) return [];
        // Listing needs a snapshot token, not a lock on every row being rendered.
        // Writers validate this token again under the per-order lock before acting.
        var drafts = await orders.GetImportDraftInfosAsync(orderIds.Distinct().ToArray());
        var userId = TryGetUser(user, out var id) ? id : 0;
        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        foreach (var draft in drafts.Values)
            SetDraftAccess(draft, userId, canManage);
        return drafts;
    }

    public async Task<Dictionary<int, ExportOrderDraftInfo>> GetExportDraftInfosAsync(IReadOnlyCollection<int> orderIds, ClaimsPrincipal user)
    {
        if (orderIds.Count == 0) return [];
        // As above, batch list reads avoid holding one transaction/row lock per order.
        var drafts = await orders.GetExportDraftInfosAsync(orderIds.Distinct().ToArray());
        var userId = TryGetUser(user, out var id) ? id : 0;
        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        foreach (var draft in drafts.Values)
            SetDraftAccess(draft, userId, canManage);
        return drafts;
    }

    public async Task<ImportOrderDraftInfo?> GetImportDraftForEditAsync(int id, ClaimsPrincipal user)
    {
        var draft = await orders.GetImportDraftForEditAsync(id);
        if (draft is not null && TryGetUser(user, out var userId))
            SetDraftAccess(draft, userId, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
        return draft;
    }

    public async Task<ExportOrderDraftInfo?> GetExportDraftForEditAsync(int id, ClaimsPrincipal user)
    {
        var draft = await orders.GetExportDraftForEditAsync(id);
        if (draft is not null && TryGetUser(user, out var userId))
            SetDraftAccess(draft, userId, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
        return draft;
    }

    private static void SetDraftAccess(ImportOrderDraftInfo draft, int userId, bool canManage)
    {
        draft.CanModify = OrderAccessPolicy.CanModify(draft.CreatedBy, userId, canManage);
        draft.CanSubmit = OrderAccessPolicy.CanSubmit(draft.CreatedBy, userId, canManage);
        draft.CanDelete = draft.CanModify && OrderStatus.CanDeleteDraft(draft.Status, draft.HasSubmissionHistory);
    }

    private static void SetDraftAccess(ExportOrderDraftInfo draft, int userId, bool canManage)
    {
        var isDamaged = !string.Equals(draft.Type, "DELIVERY", StringComparison.OrdinalIgnoreCase);
        draft.CanModify = OrderAccessPolicy.CanModify(draft.CreatedBy, userId, canManage, isDamaged);
        draft.CanSubmit = OrderAccessPolicy.CanSubmit(draft.CreatedBy, userId, canManage, isDamaged);
        draft.CanDelete = draft.CanModify && OrderStatus.CanDeleteDraft(draft.Status, draft.HasSubmissionHistory);
    }

    public async Task<(List<VImportOrderTotal> Orders, ImportOrderFilterRequest Filter, string? Error)>
        FilterImportOrdersAsync(ImportOrderFilterRequest? filter)
    {
        var (normalized, error) = OrderFilterPolicy.NormalizeImportFilter(filter);
        if (error is not null) return ([], normalized, error);
        return (await orders.GetImportTotalsAsync(normalized), normalized, null);
    }

    public static string NormalizeStatusFilter(string? status) =>
        status?.Trim().ToUpperInvariant() switch
        {
            "DRAFT" or "PENDING" or "APPROVED" or "REJECTED" or "CANCELLED" => status.Trim().ToUpperInvariant(),
            _ => string.Empty
        };

    public async Task<(ProductImportHistoryResult Result, IReadOnlyList<ProductImportHistoryItem> History, string NormalizedStatus)>
        GetProductImportHistoryAsync(int productId, string? status, ClaimsPrincipal user)
    {
        var normalizedStatus = NormalizeStatusFilter(status);
        if (!TryGetUser(user, out _)) return (ProductImportHistoryResult.Forbidden, [], normalizedStatus);
        if (productId <= 0) return (ProductImportHistoryResult.NotFound, [], normalizedStatus);
        if (!await orders.ProductExistsAsync(productId)) return (ProductImportHistoryResult.NotFound, [], normalizedStatus);

        var history = await orders.GetProductImportHistoryAsync(productId, normalizedStatus);
        return (ProductImportHistoryResult.Found, history, normalizedStatus);
    }

    public Task<OrderHistoryHeader?> GetOrderHeaderAsync(int id, bool isImport) =>
        id <= 0 ? Task.FromResult<OrderHistoryHeader?>(null) : orders.GetOrderHistoryHeaderAsync(id, isImport);

    public Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged) => orders.GetExportTotalsAsync(damaged);

    public async Task<(List<VExportOrderTotal> Orders, ExportOrderFilterRequest Filter, string? Error)>
        FilterExportOrdersAsync(bool damaged, ExportOrderFilterRequest? filter)
    {
        var scope = damaged ? ExportOrderFilterScope.DamagedOnly : ExportOrderFilterScope.DeliveryOnly;
        var (normalized, error) = OrderFilterPolicy.NormalizeExportFilter(filter, scope);
        if (error is not null) return ([], normalized, error);
        return (await orders.GetExportTotalsAsync(scope, normalized), normalized, null);
    }

    public async Task<(ExportHistoryResult Result, List<VExportOrderTotal> Orders, ExportOrderFilterRequest Filter, string? Error)>
        GetExportHistoryAsync(ExportOrderFilterRequest? filter, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out _)) return (ExportHistoryResult.Forbidden, [], new ExportOrderFilterRequest(), null);

        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        var requestedType = filter?.Type?.Trim().ToUpperInvariant();
        if (!canManage && requestedType is "DAMAGE" or "EXPIRED")
            return (ExportHistoryResult.Forbidden, [], new ExportOrderFilterRequest(), null);

        var scope = canManage ? ExportOrderFilterScope.AllExports : ExportOrderFilterScope.DeliveryOnly;
        var (normalized, error) = OrderFilterPolicy.NormalizeExportFilter(filter, scope);
        if (error is not null) return (ExportHistoryResult.InvalidRange, [], normalized, error);

        var items = await orders.GetExportTotalsAsync(scope, normalized);
        return (ExportHistoryResult.Found, items.OrderByDescending(item => item.Id).ToList(), normalized, null);
    }

    public Task<List<string>> GetDeliveryDestinationsAsync() => orders.GetDeliveryDestinationsAsync();

    private static bool TryGetUser(ClaimsPrincipal user, out int id) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out id) && id > 0 &&
        (user.IsInRole("ADMIN") || user.IsInRole("MANAGER") || user.IsInRole("EMPLOYEE"));

    public async Task<CreateOrderResult> CreateImportAsync(CreateImportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateOrderResult.Forbidden;
        if (request.SupplierId <= 0 || request.ImportDate is null || request.Code?.Trim().Length > 30 ||
            (request.Code is not null && string.IsNullOrWhiteSpace(request.Code))) return CreateOrderResult.Invalid;

        var details = request.Details ?? [];
        if (request.SubmitAfterCreate && details.Count == 0)
            return CreateOrderResult.DetailsRequiredForSubmit;
        if (details.Count > 0)
        {
            if (details.Any(d => d is null || d.ProductId <= 0 || d.Quantity <= 0 ||
                d.UnitPrice is null || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
                return CreateOrderResult.Invalid;
            if (details.Any(d => d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate))
                return CreateOrderResult.InvalidExpiryRange;
        }

        if (!await orders.SupplierIsActiveAsync(request.SupplierId)) return CreateOrderResult.SupplierUnavailable;

        var order = new ImportOrder
        {
            Code = request.Code?.Trim() ?? NewCode("PN"),
            SupplierId = request.SupplierId,
            ImportDate = request.ImportDate.Value,
            CreatedBy = userId,
            Status = OrderStatus.Draft
        };

        if (details.Count == 0 && !request.SubmitAfterCreate)
        {
            var created = await orders.CreateImportAsync(order);
            return created ? CreateOrderResult.Created : CreateOrderResult.DuplicateCode;
        }

        return await orders.CreateImportWithDetailsAsync(order, details, request.SubmitAfterCreate);
    }

    public async Task<CreateOrderResult> CreateExportAsync(CreateExportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateOrderResult.Forbidden;
        var type = request.Type?.Trim().ToUpperInvariant();
        if (type is not ("DELIVERY" or "DAMAGE" or "EXPIRED") || request.ExportDate is null)
            return CreateOrderResult.Invalid;
        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        if (type != "DELIVERY" && !canManage)
            return CreateOrderResult.Forbidden;

        if (request.Code is not null && string.IsNullOrWhiteSpace(request.Code))
            return CreateOrderResult.Invalid;

        var code = request.Code?.Trim();
        var destination = request.Destination?.Trim();
        var reason = request.Reason?.Trim();
        var details = request.Details ?? [];
        var allowAutoCode = request.AutoGenerateCode || details.Count > 0 || request.SubmitAfterCreate;

        if (code?.Length > 30)
            return CreateOrderResult.Invalid;
        if (type == "DELIVERY" && (string.IsNullOrWhiteSpace(destination) || destination.Length > 255 ||
            (string.IsNullOrEmpty(code) && !allowAutoCode)))
            return CreateOrderResult.Invalid;
        if (type != "DELIVERY" && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500))
            return CreateOrderResult.Invalid;

        if (request.SubmitAfterCreate && details.Count == 0)
            return CreateOrderResult.DetailsRequiredForSubmit;
        if (details.Count > 0 && details.Any(d => d is null || d.ProductId <= 0 || d.Quantity <= 0 ||
            (d.UnitPrice.HasValue && (d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))))
            return CreateOrderResult.Invalid;

        var order = new ExportOrder
        {
            Code = !string.IsNullOrEmpty(code) ? code : NewCode("PX"),
            Type = type,
            ExportDate = request.ExportDate.Value,
            CreatedBy = userId,
            Status = OrderStatus.Draft,
            Destination = type == "DELIVERY" ? destination : null,
            Reason = type == "DELIVERY" ? null : reason
        };

        if (details.Count == 0 && !request.SubmitAfterCreate)
        {
            var created = await orders.CreateExportAsync(order);
            return created ? CreateOrderResult.Created : CreateOrderResult.DuplicateCode;
        }

        return await orders.CreateExportWithDetailsAsync(order, details, canManage, request.SubmitAfterCreate);
    }

    private static string NewCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

    public Task<SubmitOrderResult> SubmitAsync(int id, ClaimsPrincipal user, bool isImport, string? version)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(SubmitOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(SubmitOrderResult.NotFound);
        return orders.SubmitAsync(id, userId, isImport, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), version);
    }

    public Task<ApproveOrderResult> ApproveAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId) || (!user.IsInRole("ADMIN") && !user.IsInRole("MANAGER")))
            return Task.FromResult(ApproveOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(ApproveOrderResult.NotFound);
        return orders.ApproveAsync(id, userId, isImport);
    }

    public Task<CancelOrderResult> CancelAsync(int id, string? reason, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId) || (!user.IsInRole("ADMIN") && !user.IsInRole("MANAGER")))
            return Task.FromResult(CancelOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(CancelOrderResult.NotFound);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            return Task.FromResult(CancelOrderResult.InvalidReason);
        return orders.CancelAsync(id, userId, isImport, reason.Trim());
    }

    public Task<ReopenOrderResult> ReopenAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(ReopenOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(ReopenOrderResult.NotFound);
        return orders.ReopenAsync(id, userId, isImport, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
    }

    public Task<RejectOrderResult> RejectAsync(int id, string? reason, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId) || (!user.IsInRole("ADMIN") && !user.IsInRole("MANAGER")))
            return Task.FromResult(RejectOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(RejectOrderResult.NotFound);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            return Task.FromResult(RejectOrderResult.InvalidReason);
        return orders.RejectAsync(id, userId, isImport, reason.Trim());
    }

    public Task<CopyOrderResult> CopyAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(CopyOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(CopyOrderResult.NotFound);
        return orders.CopyAsync(id, userId, isImport, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
    }

    public Task<DeleteOrderResult> DeleteDraftAsync(int id, ClaimsPrincipal user, bool isImport, string? version)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(DeleteOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(DeleteOrderResult.NotFound);
        return orders.DeleteDraftAsync(id, isImport, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), userId, version);
    }

    public Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest? request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(UpdateOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(UpdateOrderResult.NotFound);
        if (request is null || request.ImportDate is null || request.SupplierId <= 0 || request.Details is null ||
            request.Details.Any(d => d is null || d.Id < 0 || d.ProductId is <= 0 || (d.Id == 0 && d.ProductId is null)) ||
            request.Details.Where(d => d.Id > 0).Select(d => d.Id).Distinct().Count() != request.Details.Count(d => d.Id > 0))
            return Task.FromResult(UpdateOrderResult.Invalid);
        if (request.Details.Any(d => d.Quantity <= 0))
            return Task.FromResult(UpdateOrderResult.InvalidQuantity);
        if (request.Details.Any(d => d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
            return Task.FromResult(UpdateOrderResult.InvalidUnitPrice);
        if (request.Details.Any(d => d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate))
            return Task.FromResult(UpdateOrderResult.InvalidExpiryRange);
        return orders.UpdateImportAsync(id, request, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), userId);
    }

    public Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest? request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(UpdateOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(UpdateOrderResult.NotFound);
        if (request is null || request.ExportDate is null || request.Details is null ||
            request.Destination?.Trim().Length > 255 || request.Reason?.Trim().Length > 500 ||
            request.Details.Any(d => d is null || d.Id < 0 || d.ProductId is <= 0 || (d.Id == 0 && d.ProductId is null)) ||
            request.Details.Where(d => d.Id > 0).Select(d => d.Id).Distinct().Count() != request.Details.Count(d => d.Id > 0))
            return Task.FromResult(UpdateOrderResult.Invalid);
        if (request.Details.Any(d => d.Quantity <= 0))
            return Task.FromResult(UpdateOrderResult.InvalidQuantity);
        if (request.Details.Any(d => d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
            return Task.FromResult(UpdateOrderResult.InvalidUnitPrice);
        return orders.UpdateExportAsync(id, request, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), userId);
    }

    public Task<AddDetailsResult> AddImportDetailsAsync(int id, AddImportDetailsRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(AddDetailsResult.Forbidden);
        if (id <= 0) return Task.FromResult(AddDetailsResult.NotFound);
        if (request.Details is null || request.Details.Count == 0 || request.Details.Any(d => d is null ||
            d.ProductId <= 0 || d.Quantity <= 0 || d.UnitPrice is null || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m ||
            (d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate)))
            return Task.FromResult(AddDetailsResult.Invalid);
        return orders.AddImportDetailsAsync(id, request.Details, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), userId);
    }

    public Task<AddDetailsResult> AddExportDetailsAsync(int id, AddExportDetailsRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(AddDetailsResult.Forbidden);
        if (id <= 0) return Task.FromResult(AddDetailsResult.NotFound);
        if (request.Details is null || request.Details.Count == 0 || request.Details.Any(d => d is null ||
            d.ProductId <= 0 || d.Quantity <= 0 || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
            return Task.FromResult(AddDetailsResult.Invalid);
        return orders.AddExportDetailsAsync(id, request.Details, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"), userId);
    }
}
