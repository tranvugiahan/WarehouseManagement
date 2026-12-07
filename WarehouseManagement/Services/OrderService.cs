using System.Security.Claims;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum CreateOrderResult { Created, Forbidden, Invalid, SupplierUnavailable }
public enum CreateDraftOrderResult { Created, Forbidden, Invalid, SupplierUnavailable, ProductUnavailable, InsufficientStock }
public enum SubmitOrderResult { Submitted, Forbidden, NotFound, NotDraft, Empty, InsufficientStock }
public enum CopyOrderResult { Created, Forbidden, NotFound, SupplierUnavailable, ProductUnavailable, PriceNotAllowed, InsufficientStock }
public enum DeleteOrderResult { Deleted, Forbidden, NotFound, NotDeletable }
public enum UpdateOrderResult { Updated, Forbidden, NotFound, NotDraft, Invalid, InsufficientStock }
public enum AddDetailsResult { Added, Forbidden, NotFound, NotDraft, Invalid, ProductUnavailable, InsufficientStock }
public enum ApproveOrderResult { Approved, Forbidden, NotFound, NotPending, InsufficientStock, InventoryUnavailable }
public enum ReopenOrderResult { Reopened, Forbidden, NotFound, NotRejected }
public enum RejectOrderResult { Rejected, Forbidden, NotFound, NotPending, InvalidReason }

public sealed class OrderService(OrderRepository orders)
{
    public Task<List<VImportOrderTotal>> GetImportTotalsAsync() => orders.GetImportTotalsAsync();

    public Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged) => orders.GetExportTotalsAsync(damaged);

    public Task<ImportOrderPageData> GetImportPageDataAsync() => orders.GetImportPageDataAsync();

    public Task<ExportOrderPageData> GetExportPageDataAsync(bool damaged) => orders.GetExportPageDataAsync(damaged);

    public async Task<CreateDraftOrderResult> CreateImportDraftAsync(CreateImportDraftRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateDraftOrderResult.Forbidden;
        if (request.SupplierId <= 0 || request.ImportDate is null) return CreateDraftOrderResult.Invalid;

        var lines = request.Details ?? [];
        if (lines.Any(d => d is null || d.ProductId <= 0 || d.Quantity <= 0 || d.UnitPrice is null ||
            d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m ||
            (d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate)))
            return CreateDraftOrderResult.Invalid;

        var order = new ImportOrder
        {
            Code = NewCode("PN"),
            SupplierId = request.SupplierId,
            ImportDate = request.ImportDate.Value,
            CreatedBy = userId,
            Status = OrderStatus.Draft
        };
        return await orders.CreateImportWithDetailsAsync(order, lines);
    }

    public async Task<CreateDraftOrderResult> CreateExportDraftAsync(CreateExportDraftRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateDraftOrderResult.Forbidden;
        var type = request.Type?.Trim().ToUpperInvariant();
        if (type is not ("DELIVERY" or "DAMAGE" or "EXPIRED") || request.ExportDate is null)
            return CreateDraftOrderResult.Invalid;
        var canManage = user.IsInRole("ADMIN") || user.IsInRole("MANAGER");
        if (type != "DELIVERY" && !canManage)
            return CreateDraftOrderResult.Forbidden;

        var destination = request.Destination?.Trim();
        var reason = request.Reason?.Trim();
        if ((type == "DELIVERY" && (string.IsNullOrWhiteSpace(destination) || destination.Length > 255)) ||
            (type != "DELIVERY" && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)))
            return CreateDraftOrderResult.Invalid;

        var lines = request.Details ?? [];
        if (lines.Any(d => d is null || d.ProductId <= 0 || d.Quantity <= 0 ||
            d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
            return CreateDraftOrderResult.Invalid;

        var order = new ExportOrder
        {
            Code = NewCode("PX"),
            Type = type,
            ExportDate = request.ExportDate.Value,
            CreatedBy = userId,
            Status = OrderStatus.Draft,
            Destination = type == "DELIVERY" ? destination : null,
            Reason = type == "DELIVERY" ? null : reason
        };
        return await orders.CreateExportWithDetailsAsync(order, lines, canManage);
    }

    private static bool TryGetUser(ClaimsPrincipal user, out int id) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out id) && id > 0 &&
        (user.IsInRole("ADMIN") || user.IsInRole("MANAGER") || user.IsInRole("EMPLOYEE"));

    public async Task<CreateOrderResult> CreateImportAsync(CreateImportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateOrderResult.Forbidden;
        if (request.SupplierId <= 0 || request.ImportDate is null) return CreateOrderResult.Invalid;
        if (!await orders.SupplierIsActiveAsync(request.SupplierId)) return CreateOrderResult.SupplierUnavailable;

        await orders.CreateImportAsync(new ImportOrder
        {
            Code = NewCode("PN"), SupplierId = request.SupplierId, ImportDate = request.ImportDate.Value,
            CreatedBy = userId, Status = OrderStatus.Draft
        });
        return CreateOrderResult.Created;
    }

    public async Task<CreateOrderResult> CreateExportAsync(CreateExportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId)) return CreateOrderResult.Forbidden;
        var type = request.Type?.Trim().ToUpperInvariant();
        if (type is not ("DELIVERY" or "DAMAGE" or "EXPIRED") || request.ExportDate is null)
            return CreateOrderResult.Invalid;
        if (type != "DELIVERY" && !user.IsInRole("ADMIN") && !user.IsInRole("MANAGER"))
            return CreateOrderResult.Forbidden;
        var destination = request.Destination?.Trim();
        var reason = request.Reason?.Trim();
        if ((type == "DELIVERY" && (string.IsNullOrWhiteSpace(destination) || destination.Length > 255)) ||
            (type != "DELIVERY" && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)))
            return CreateOrderResult.Invalid;

        await orders.CreateExportAsync(new ExportOrder
        {
            Code = NewCode("PX"), Type = type, ExportDate = request.ExportDate.Value, CreatedBy = userId,
            Status = OrderStatus.Draft, Destination = type == "DELIVERY" ? destination : null,
            Reason = type == "DELIVERY" ? null : reason
        });
        return CreateOrderResult.Created;
    }

    private static string NewCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

    public Task<SubmitOrderResult> SubmitAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId)) return Task.FromResult(SubmitOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(SubmitOrderResult.NotFound);
        return orders.SubmitAsync(id, userId, isImport);
    }

    public Task<ApproveOrderResult> ApproveAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out var userId) || (!user.IsInRole("ADMIN") && !user.IsInRole("MANAGER")))
            return Task.FromResult(ApproveOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(ApproveOrderResult.NotFound);
        return orders.ApproveAsync(id, userId, isImport);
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

    public Task<DeleteOrderResult> DeleteDraftAsync(int id, ClaimsPrincipal user, bool isImport)
    {
        if (!TryGetUser(user, out _)) return Task.FromResult(DeleteOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(DeleteOrderResult.NotFound);
        return orders.DeleteDraftAsync(id, isImport, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
    }

    public Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out _)) return Task.FromResult(UpdateOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(UpdateOrderResult.NotFound);
        if (request.ImportDate is null || request.SupplierId <= 0 || request.Details is null ||
            request.Details.Any(d => d.Id <= 0 || d.Quantity <= 0 || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m ||
                (d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate)) ||
            request.Details.Select(d => d.Id).Distinct().Count() != request.Details.Count)
            return Task.FromResult(UpdateOrderResult.Invalid);
        return orders.UpdateImportAsync(id, request);
    }

    public Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out _)) return Task.FromResult(UpdateOrderResult.Forbidden);
        if (id <= 0) return Task.FromResult(UpdateOrderResult.NotFound);
        if (request.ExportDate is null || request.Details is null || request.Destination?.Length > 255 || request.Reason?.Length > 500 ||
            request.Details.Any(d => d.Id <= 0 || d.Quantity <= 0 || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m) ||
            request.Details.Select(d => d.Id).Distinct().Count() != request.Details.Count)
            return Task.FromResult(UpdateOrderResult.Invalid);
        return orders.UpdateExportAsync(id, request, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
    }

    public Task<AddDetailsResult> AddImportDetailsAsync(int id, AddImportDetailsRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out _)) return Task.FromResult(AddDetailsResult.Forbidden);
        if (id <= 0) return Task.FromResult(AddDetailsResult.NotFound);
        if (request.Details is null || request.Details.Count == 0 || request.Details.Any(d => d is null ||
            d.ProductId <= 0 || d.Quantity <= 0 || d.UnitPrice is null || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m ||
            (d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate)))
            return Task.FromResult(AddDetailsResult.Invalid);
        return orders.AddImportDetailsAsync(id, request.Details);
    }

    public Task<AddDetailsResult> AddExportDetailsAsync(int id, AddExportDetailsRequest request, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out _)) return Task.FromResult(AddDetailsResult.Forbidden);
        if (id <= 0) return Task.FromResult(AddDetailsResult.NotFound);
        if (request.Details is null || request.Details.Count == 0 || request.Details.Any(d => d is null ||
            d.ProductId <= 0 || d.Quantity <= 0 || d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m))
            return Task.FromResult(AddDetailsResult.Invalid);
        return orders.AddExportDetailsAsync(id, request.Details, user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));
    }
}
