using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Text.Json;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed record OrderHistoryHeader(int OrderId, string Code, string Status, bool IsDamaged, bool Restricted);

public sealed class OrderRepository(WarehouseDbContext db) : IOrderStore
{
    public async Task<OrderHistoryHeader?> GetOrderHistoryHeaderAsync(int id, bool isImport)
    {
        if (isImport)
            return await db.ImportOrders.AsNoTracking()
                .Where(o => o.Id == id)
                .Select(o => new OrderHistoryHeader(o.Id, o.Code, o.Status, false, false))
                .SingleOrDefaultAsync();

        var export = await db.ExportOrders.AsNoTracking()
            .Where(o => o.Id == id)
            .Select(o => new { o.Id, o.Code, o.Status, o.Type })
            .SingleOrDefaultAsync();
        if (export is null) return null;

        var isDamaged = !string.Equals(export.Type, "DELIVERY", StringComparison.OrdinalIgnoreCase);
        return new OrderHistoryHeader(export.Id, export.Code, export.Status, isDamaged, isDamaged);
    }

    public async Task<(bool Exists, bool Restricted)> GetHistoryAccessAsync(int id, bool isImport)
    {
        var header = await GetOrderHistoryHeaderAsync(id, isImport);
        return header is null ? (false, false) : (true, header.Restricted);
    }

    public Task<OrderDetailViewModel?> GetOrderDetailAsync(int id, bool isImport) =>
        ReadUnderOrderLockAsync(id, isImport, () => ReadOrderDetailAsync(id, isImport));

    public Task<ImportOrderDraftInfo?> GetImportDraftForEditAsync(int id) =>
        ReadUnderOrderLockAsync(id, true, async () => (await GetImportDraftInfosAsync([id])).GetValueOrDefault(id));

    public Task<ExportOrderDraftInfo?> GetExportDraftForEditAsync(int id) =>
        ReadUnderOrderLockAsync(id, false, async () => (await GetExportDraftInfosAsync([id])).GetValueOrDefault(id));

    // Use the same parent lock as every draft writer until the header, lines and
    // history have all been read. The lock ends before the view is rendered.
    private async Task<T> ReadUnderOrderLockAsync<T>(int id, bool isImport, Func<Task<T>> read)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (isImport)
            await FindImportOrderForWrite(id).AsNoTracking().SingleOrDefaultAsync();
        else
            await FindExportOrderForWrite(id).AsNoTracking().SingleOrDefaultAsync();
        var result = await read();
        await transaction.CommitAsync();
        return result;
    }

    private async Task<OrderDetailViewModel?> ReadOrderDetailAsync(int id, bool isImport)
    {
        if (isImport)
        {
            var order = await db.ImportOrders.AsNoTracking()
                .Include(o => o.Supplier)
                .Include(o => o.CreatedByNavigation)
                .Include(o => o.ApprovedByNavigation)
                .Include(o => o.ImportOrderDetails)
                    .ThenInclude(d => d.Product)
                    .ThenInclude(p => p.Unit)
                .SingleOrDefaultAsync(o => o.Id == id);
            if (order is null) return null;

            var history = await GetStatusHistoryAsync(id, true);
            var hasSubmissionHistory = history.Any(h =>
                !string.Equals(h.NewStatus, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(h.OldStatus) && !string.Equals(h.OldStatus, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase)));
            var cancelReason = history
                .LastOrDefault(h => string.Equals(h.NewStatus, OrderStatus.Cancelled, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(h.Reason))
                ?.Reason;

            return new OrderDetailViewModel
            {
                IsImport = true,
                Id = order.Id,
                Code = order.Code,
                Status = order.Status,
                OrderType = "IMPORT",
                IsDamaged = false,
                SupplierId = order.SupplierId,
                SupplierName = order.Supplier?.Name ?? $"#{order.SupplierId}",
                OrderDate = order.ImportDate,
                CreatedAt = order.CreatedAt,
                CreatedBy = order.CreatedBy,
                CreatedByName = FormatUserDisplayName(order.CreatedByNavigation, order.CreatedBy),
                ApprovedBy = order.ApprovedBy,
                ApprovedByName = order.ApprovedBy.HasValue
                    ? FormatUserDisplayName(order.ApprovedByNavigation, order.ApprovedBy.Value)
                    : null,
                RejectionReason = order.RejectionReason,
                CancelReason = cancelReason,
                HasSubmissionHistory = hasSubmissionHistory,
                DraftVersion = order.Status == OrderStatus.Draft
                    ? OrderDraftVersion.ForImport(order, order.ImportOrderDetails, history.Select(h => h.Id).DefaultIfEmpty().Max())
                    : null,
                Lines = order.ImportOrderDetails
                    .OrderBy(d => d.Id)
                    .Select(d => new OrderDetailLineViewModel
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductSku = d.Product?.Sku ?? string.Empty,
                        ProductName = d.Product?.Name ?? $"#{d.ProductId}",
                        UnitName = d.Product?.Unit?.Name ?? string.Empty,
                        HasExpiry = d.Product?.HasExpiry ?? false,
                        Quantity = d.Quantity,
                        UnitPrice = d.UnitPrice,
                        ManufacturingDate = d.ManufacturingDate,
                        ExpiryDate = d.ExpiryDate
                    })
                    .ToList(),
                StatusHistory = history
            };
        }

        var export = await db.ExportOrders.AsNoTracking()
            .Include(o => o.CreatedByNavigation)
            .Include(o => o.ApprovedByNavigation)
            .Include(o => o.ExportOrderDetails)
                .ThenInclude(d => d.Product)
                .ThenInclude(p => p.Unit)
            .SingleOrDefaultAsync(o => o.Id == id);
        if (export is null) return null;

        var exportHistory = await GetStatusHistoryAsync(id, false);
        var exportHasSubmissionHistory = exportHistory.Any(h =>
            !string.Equals(h.NewStatus, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(h.OldStatus) && !string.Equals(h.OldStatus, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase)));
        var exportCancelReason = exportHistory
            .LastOrDefault(h => string.Equals(h.NewStatus, OrderStatus.Cancelled, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(h.Reason))
            ?.Reason;
        var isDamaged = !string.Equals(export.Type, "DELIVERY", StringComparison.OrdinalIgnoreCase);

        return new OrderDetailViewModel
        {
            IsImport = false,
            Id = export.Id,
            Code = export.Code,
            Status = export.Status,
            OrderType = export.Type,
            IsDamaged = isDamaged,
            Destination = export.Destination,
            OrderDate = export.ExportDate,
            CreatedAt = export.CreatedAt,
            CreatedBy = export.CreatedBy,
            CreatedByName = FormatUserDisplayName(export.CreatedByNavigation, export.CreatedBy),
            ApprovedBy = export.ApprovedBy,
            ApprovedByName = export.ApprovedBy.HasValue
                ? FormatUserDisplayName(export.ApprovedByNavigation, export.ApprovedBy.Value)
                : null,
            Reason = export.Reason,
            RejectionReason = export.RejectionReason,
            CancelReason = exportCancelReason,
            HasSubmissionHistory = exportHasSubmissionHistory,
            DraftVersion = export.Status == OrderStatus.Draft
                ? OrderDraftVersion.ForExport(export, export.ExportOrderDetails, exportHistory.Select(h => h.Id).DefaultIfEmpty().Max())
                : null,
            Lines = export.ExportOrderDetails
                .OrderBy(d => d.Id)
                .Select(d => new OrderDetailLineViewModel
                {
                    Id = d.Id,
                    ProductId = d.ProductId,
                    ProductSku = d.Product?.Sku ?? string.Empty,
                    ProductName = d.Product?.Name ?? $"#{d.ProductId}",
                    UnitName = d.Product?.Unit?.Name ?? string.Empty,
                    Quantity = d.Quantity,
                    UnitPrice = d.UnitPrice
                })
                .ToList(),
            StatusHistory = exportHistory
        };
    }

    private static string FormatUserDisplayName(User? user, int fallbackId)
    {
        if (!string.IsNullOrWhiteSpace(user?.FullName)) return user.FullName;
        if (!string.IsNullOrWhiteSpace(user?.Username)) return user.Username;
        return $"User #{fallbackId}";
    }

    public Task<List<StatusHistory>> GetStatusHistoryAsync(int id, bool isImport) =>
        db.StatusHistories.AsNoTracking()
            .Include(h => h.ChangedByNavigation)
            .Where(h => h.DocumentType == (isImport ? "IMPORT_ORDER" : "EXPORT_ORDER") && h.DocumentId == id)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).ToListAsync();

    public Task<List<VImportOrderTotal>> GetImportTotalsAsync(ImportOrderFilterRequest? filter = null) =>
        OrderImportTotals(db.VImportOrderTotals.AsNoTracking(), db.ImportOrders.AsNoTracking(), filter).ToListAsync();

    public static IQueryable<VImportOrderTotal> OrderImportTotals(IQueryable<VImportOrderTotal> totals, IQueryable<ImportOrder> orders, ImportOrderFilterRequest? filter = null) =>
        from total in OrderFilterPolicy.ApplyImportFilter(totals, filter)
         join order in orders on total.Id equals order.Id
         orderby total.Status == OrderStatus.Draft ? 0 : total.Status == OrderStatus.Pending ? 1 :
             total.Status == OrderStatus.Approved ? 2 : total.Status == OrderStatus.Rejected ? 3 :
             total.Status == OrderStatus.Cancelled ? 5 : 4, order.CreatedAt descending, total.Id descending
         select total;

    public async Task<Dictionary<int, ImportOrderDraftInfo>> GetImportDraftInfosAsync(IReadOnlyCollection<int> orderIds)
    {
        if (orderIds.Count == 0) return new Dictionary<int, ImportOrderDraftInfo>();

        var ids = orderIds.Distinct().ToArray();
        var orders = await db.ImportOrders.AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .Select(o => new { o.Id, o.CreatedBy, o.Code, o.Status, o.SupplierId, SupplierName = o.Supplier.Name, o.ImportDate, o.RejectionReason })
            .ToListAsync();

        var details = await db.ImportOrderDetails.AsNoTracking()
            .Where(d => ids.Contains(d.ImportOrderId))
            .OrderBy(d => d.Id)
            .Select(d => new
            {
                d.ImportOrderId,
                Item = new ImportOrderDraftDetailItem
                {
                    Id = d.Id,
                    ProductId = d.ProductId,
                    ProductSku = d.Product.Sku,
                    ProductName = d.Product.Name,
                    HasExpiry = d.Product.HasExpiry,
                    Quantity = d.Quantity,
                    UnitPrice = d.UnitPrice,
                    ManufacturingDate = d.ManufacturingDate,
                    ExpiryDate = d.ExpiryDate
                }
            })
            .ToListAsync();

        var historyByOrder = await GetDraftHistoriesAsync(ids, "IMPORT_ORDER");

        var detailsByOrder = details
            .GroupBy(x => x.ImportOrderId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Item).ToList());

        var result = new Dictionary<int, ImportOrderDraftInfo>(orders.Count);
        foreach (var order in orders)
        {
            var history = historyByOrder.GetValueOrDefault(order.Id);
            result[order.Id] = new ImportOrderDraftInfo
            {
                OrderId = order.Id,
                CreatedBy = order.CreatedBy,
                Code = order.Code,
                Status = order.Status,
                SupplierId = order.SupplierId,
                SupplierName = order.SupplierName,
                ImportDate = order.ImportDate,
                RejectionReason = order.RejectionReason,
                HasSubmissionHistory = history?.HasSubmission ?? false,
                LastStatusHistoryId = history?.LastId ?? 0,
                Details = detailsByOrder.TryGetValue(order.Id, out var lines) ? lines : []
            };
        }
        return result;
    }

    public async Task<Dictionary<int, ExportOrderDraftInfo>> GetExportDraftInfosAsync(IReadOnlyCollection<int> orderIds)
    {
        if (orderIds.Count == 0) return new Dictionary<int, ExportOrderDraftInfo>();

        var ids = orderIds.Distinct().ToArray();
        var orders = await db.ExportOrders.AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .Select(o => new { o.Id, o.CreatedBy, o.Code, o.Type, o.Status, o.ExportDate, o.Destination, o.Reason, o.RejectionReason })
            .ToListAsync();

        var details = await db.ExportOrderDetails.AsNoTracking()
            .Where(d => ids.Contains(d.ExportOrderId))
            .OrderBy(d => d.Id)
            .Select(d => new
            {
                d.ExportOrderId,
                Item = new ExportOrderDraftDetailItem
                {
                    Id = d.Id,
                    ProductId = d.ProductId,
                    ProductSku = d.Product.Sku,
                    ProductName = d.Product.Name,
                    Quantity = d.Quantity,
                    UnitPrice = d.UnitPrice,
                    AvailableStock = d.Product.Inventory == null ? null : d.Product.Inventory.Quantity
                }
            })
            .ToListAsync();

        var historyByOrder = await GetDraftHistoriesAsync(ids, "EXPORT_ORDER");

        var detailsByOrder = details
            .GroupBy(x => x.ExportOrderId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Item).ToList());

        var result = new Dictionary<int, ExportOrderDraftInfo>(orders.Count);
        foreach (var order in orders)
        {
            var history = historyByOrder.GetValueOrDefault(order.Id);
            result[order.Id] = new ExportOrderDraftInfo
            {
                OrderId = order.Id,
                CreatedBy = order.CreatedBy,
                Code = order.Code,
                Type = order.Type,
                Status = order.Status,
                ExportDate = order.ExportDate,
                Destination = order.Destination,
                Reason = order.Reason,
                RejectionReason = order.RejectionReason,
                HasSubmissionHistory = history?.HasSubmission ?? false,
                LastStatusHistoryId = history?.LastId ?? 0,
                Details = detailsByOrder.TryGetValue(order.Id, out var lines) ? lines : []
            };
        }
        return result;
    }

    private sealed record DraftHistory(long LastId, bool HasSubmission);

    private Task<Dictionary<int, DraftHistory>> GetDraftHistoriesAsync(int[] ids, string documentType) =>
        db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == documentType && ids.Contains(h.DocumentId))
            .GroupBy(h => h.DocumentId)
            .Select(g => new
            {
                DocumentId = g.Key,
                LastId = g.Max(h => h.Id),
                HasSubmission = g.Max(h =>
                    h.NewStatus != OrderStatus.Draft || (h.OldStatus != null && h.OldStatus != OrderStatus.Draft) ? 1 : 0) > 0
            })
            .ToDictionaryAsync(h => h.DocumentId, h => new DraftHistory(h.LastId, h.HasSubmission));

    private async Task<long> GetLatestStatusHistoryIdAsync(int id, string documentType) =>
        await db.StatusHistories.Where(h => h.DocumentType == documentType && h.DocumentId == id)
            .MaxAsync(h => (long?)h.Id) ?? 0;

    public Task<bool> ProductExistsAsync(int productId) =>
        db.Products.AsNoTracking().AnyAsync(p => p.Id == productId);

    public Task<List<ProductImportHistoryItem>> GetProductImportHistoryAsync(int productId, string? status = null)
    {
        var query = db.ImportOrderDetails
            .AsNoTracking()
            .Where(d => d.ProductId == productId);

        if (!string.IsNullOrEmpty(status))
            query = query.Where(d => d.ImportOrder.Status == status);

        return query
            .OrderByDescending(d => d.ImportOrder.ImportDate)
            .ThenByDescending(d => d.ImportOrder.CreatedAt)
            .ThenByDescending(d => d.ImportOrderId)
            .ThenByDescending(d => d.Id)
            .Select(d => new ProductImportHistoryItem
            {
                ImportDetailId = d.Id,
                ImportOrderId = d.ImportOrderId,
                ImportCode = d.ImportOrder.Code,
                ImportDate = d.ImportOrder.ImportDate,
                SupplierName = d.ImportOrder.Supplier.Name,
                Quantity = d.Quantity,
                UnitPrice = d.UnitPrice,
                ManufacturingDate = d.ManufacturingDate,
                ExpiryDate = d.ExpiryDate,
                Status = d.ImportOrder.Status,
                CreatedByName = d.ImportOrder.CreatedByNavigation.FullName,
                CreatedAt = d.ImportOrder.CreatedAt
            })
            .ToListAsync();
    }

    public Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged, ExportOrderFilterRequest? filter = null) =>
        GetExportTotalsAsync(damaged ? ExportOrderFilterScope.DamagedOnly : ExportOrderFilterScope.DeliveryOnly, filter);

    public Task<List<VExportOrderTotal>> GetExportTotalsAsync(ExportOrderFilterScope scope, ExportOrderFilterRequest? filter = null) =>
        OrderExportTotals(db.VExportOrderTotals.AsNoTracking(), db.ExportOrders.AsNoTracking(), scope, filter).ToListAsync();

    public static IQueryable<VExportOrderTotal> OrderExportTotals(IQueryable<VExportOrderTotal> totals, IQueryable<ExportOrder> orders, ExportOrderFilterScope scope, ExportOrderFilterRequest? filter = null) =>
        from total in OrderFilterPolicy.ApplyExportFilter(totals, filter, scope)
         join order in orders on total.Id equals order.Id
         orderby total.Status == OrderStatus.Draft ? 0 : total.Status == OrderStatus.Pending ? 1 :
             total.Status == OrderStatus.Approved ? 2 : total.Status == OrderStatus.Rejected ? 3 :
             total.Status == OrderStatus.Cancelled ? 5 : 4, order.CreatedAt descending, total.Id descending
         select total;

    public async Task<List<string>> GetDeliveryDestinationsAsync()
    {
        var destinations = await db.ExportOrders.AsNoTracking()
            .Where(o => o.Type == "DELIVERY" && o.Destination != null && o.Destination != "")
            .Select(o => o.Destination!)
            .Distinct()
            .ToListAsync();

        return destinations
            .Select(d => d.Trim())
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public Task<bool> SupplierIsActiveAsync(int id) =>
        db.Suppliers.AnyAsync(s => s.Id == id && s.Status == "ACTIVE");

    public async Task<string?> CreateEntryAsync(OrderEntryRequest request, int userId, bool isImport)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == request.ProductId);
        if (product is null) return "Sản phẩm không tồn tại. Vui lòng chọn sản phẩm khác.";
        if (product.Status != "ACTIVE") return $"{product.Name} đã ngừng kinh doanh. Vui lòng chọn sản phẩm khác.";
        if (isImport && !await SupplierIsActiveAsync(request.SupplierId)) return "Nhà cung cấp không tồn tại hoặc đã ngừng sử dụng.";
        if (isImport && product.HasExpiry && request.ExpiryDate is null) return "Sản phẩm này yêu cầu hạn sử dụng.";
        if (!isImport)
        {
            var stock = await db.Inventories.Where(i => i.ProductId == product.Id).Select(i => (int?)i.Quantity).SingleOrDefaultAsync();
            if (stock is null || request.Quantity > stock.Value) return "Số lượng xuất vượt quá tồn kho khả dụng.";
        }
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        ImportOrder? newImport = null;
        ExportOrder? newExport = null;
        if (isImport)
        {
            newImport = new ImportOrder { Code = NewCopyCode("PN"), SupplierId = request.SupplierId,
                CreatedBy = userId, ImportDate = today, Status = "DRAFT", ImportOrderDetails = [new ImportOrderDetail {
                    ProductId = product.Id, Quantity = request.Quantity, UnitPrice = request.UnitPrice!.Value, ExpiryDate = request.ExpiryDate }] };
            db.ImportOrders.Add(newImport);
        }
        else
        {
            newExport = new ExportOrder { Code = request.Code!.Trim(), Type = "DELIVERY", Destination = request.Destination!.Trim(),
                CreatedBy = userId, ExportDate = request.ExportDate!.Value, Status = "DRAFT", ExportOrderDetails = [new ExportOrderDetail {
                    ProductId = product.Id, Quantity = request.Quantity, UnitPrice = product.ExportPrice }] };
            db.ExportOrders.Add(newExport);
        }
        try
        {
            await db.SaveChangesAsync();
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "CREATE",
                Module = isImport ? "IMPORT" : "EXPORT",
                ReferenceId = isImport ? newImport!.Id : newExport!.Id,
                Metadata = isImport
                    ? JsonSerializer.Serialize(new { code = newImport!.Code })
                    : JsonSerializer.Serialize(new { code = newExport!.Code, type = newExport.Type })
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_export_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            return "Mã phiếu xuất đã tồn tại.";
        }
    }

    public async Task<bool> CreateImportAsync(ImportOrder order)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.ImportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_import_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.Entry(order).State = EntityState.Detached;
            return false;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = order.CreatedBy,
            Action = "CREATE",
            Module = "IMPORT",
            ReferenceId = order.Id,
            Metadata = JsonSerializer.Serialize(new { code = order.Code })
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<CreateOrderResult> CreateImportWithDetailsAsync(
        ImportOrder order, List<AddImportDetailRequest> details, bool submitAfterCreate)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await db.ImportOrders.AnyAsync(o => o.Code == order.Code))
            return CreateOrderResult.DuplicateCode;
        if (!await SupplierIsActiveAsync(order.SupplierId))
            return CreateOrderResult.SupplierUnavailable;
        if (submitAfterCreate && details.Count == 0)
            return CreateOrderResult.DetailsRequiredForSubmit;

        if (details.Count > 0)
        {
            var ids = details.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE")
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != ids.Length)
                return CreateOrderResult.ProductUnavailable;
            if (details.Any(d => products[d.ProductId].HasExpiry && d.ExpiryDate is null))
                return CreateOrderResult.ExpiryRequired;
            if (details.Any(d => d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate))
                return CreateOrderResult.InvalidExpiryRange;

            foreach (var line in details)
            {
                order.ImportOrderDetails.Add(new ImportOrderDetail
                {
                    ProductId = line.ProductId,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice!.Value,
                    ManufacturingDate = line.ManufacturingDate,
                    ExpiryDate = line.ExpiryDate
                });
            }
        }

        order.Status = OrderStatus.Draft;
        db.ImportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_import_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.ChangeTracker.Clear();
            return CreateOrderResult.DuplicateCode;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 50011 or 50012)
        {
            db.ChangeTracker.Clear();
            return sql.Number == 50012 ? CreateOrderResult.ExpiryRequired : CreateOrderResult.ProductUnavailable;
        }

        var now = AuditLogPolicy.NowGmt7();
        db.AuditLogs.Add(new AuditLog
        {
            UserId = order.CreatedBy,
            Action = "CREATE",
            Module = "IMPORT",
            ReferenceId = order.Id,
            Metadata = JsonSerializer.Serialize(new { code = order.Code }),
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        if (submitAfterCreate)
        {
            if (db.Database.IsSqlServer())
            {
                try
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_import_order @id={order.Id}, @user_id={order.CreatedBy}");
                }
                catch (SqlException ex) when (ex.Number is 50040 or 50041 or 50042)
                {
                    db.ChangeTracker.Clear();
                    return ex.Number == 50042 ? CreateOrderResult.DetailsRequiredForSubmit : CreateOrderResult.Invalid;
                }
            }
            else
            {
                order.Status = OrderStatus.Pending;
                db.StatusHistories.Add(new StatusHistory
                {
                    DocumentType = "IMPORT_ORDER",
                    DocumentId = order.Id,
                    OldStatus = OrderStatus.Draft,
                    NewStatus = OrderStatus.Pending,
                    Reason = null,
                    ChangedBy = order.CreatedBy,
                    ChangedAt = now
                });
                db.AuditLogs.Add(new AuditLog
                {
                    UserId = order.CreatedBy,
                    Action = "SUBMIT",
                    Module = "IMPORT",
                    ReferenceId = order.Id,
                    Metadata = JsonSerializer.Serialize(new { code = order.Code }),
                    CreatedAt = now
                });
                await db.SaveChangesAsync();
            }
        }

        await transaction.CommitAsync();
        return submitAfterCreate ? CreateOrderResult.CreatedAndSubmitted : CreateOrderResult.Created;
    }

    public async Task<bool> CreateExportAsync(ExportOrder order)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.ExportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_export_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.Entry(order).State = EntityState.Detached;
            return false;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = order.CreatedBy,
            Action = "CREATE",
            Module = "EXPORT",
            ReferenceId = order.Id,
            Metadata = JsonSerializer.Serialize(new { code = order.Code, type = order.Type })
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<CreateOrderResult> CreateExportWithDetailsAsync(
        ExportOrder order, List<AddExportDetailRequest> details, bool canManage, bool submitAfterCreate)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (order.Type != "DELIVERY" && !canManage)
            return CreateOrderResult.Forbidden;
        if (await db.ExportOrders.AnyAsync(o => o.Code == order.Code))
            return CreateOrderResult.DuplicateCode;
        if (submitAfterCreate && details.Count == 0)
            return CreateOrderResult.DetailsRequiredForSubmit;

        if (details.Count > 0)
        {
            var ids = details.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE")
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != ids.Length)
                return CreateOrderResult.ProductUnavailable;
            if (!canManage && details.Any(d => d.UnitPrice.HasValue && d.UnitPrice.Value != products[d.ProductId].ExportPrice))
                return CreateOrderResult.PriceNotAllowed;

            var stocks = await db.Inventories.Where(i => ids.Contains(i.ProductId))
                .ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
            if (!OrderStockPolicy.FitsAvailableStock(details.Select(d => (d.ProductId, d.Quantity)), stocks))
                return CreateOrderResult.InsufficientStock;

            foreach (var line in details)
            {
                order.ExportOrderDetails.Add(new ExportOrderDetail
                {
                    ProductId = line.ProductId,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice ?? products[line.ProductId].ExportPrice
                });
            }
        }

        order.Status = OrderStatus.Draft;
        db.ExportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_export_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.ChangeTracker.Clear();
            return CreateOrderResult.DuplicateCode;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 50014 or 50016)
        {
            db.ChangeTracker.Clear();
            return sql.Number == 50016 ? CreateOrderResult.Forbidden : CreateOrderResult.ProductUnavailable;
        }

        var now = AuditLogPolicy.NowGmt7();
        db.AuditLogs.Add(new AuditLog
        {
            UserId = order.CreatedBy,
            Action = "CREATE",
            Module = "EXPORT",
            ReferenceId = order.Id,
            Metadata = JsonSerializer.Serialize(new { code = order.Code, type = order.Type }),
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        if (submitAfterCreate)
        {
            if (db.Database.IsSqlServer())
            {
                try
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_export_order @id={order.Id}, @user_id={order.CreatedBy}");
                }
                catch (SqlException ex) when (ex.Number is 50034 or 50041 or 50042 or 50043)
                {
                    db.ChangeTracker.Clear();
                    return ex.Number switch
                    {
                        50034 => CreateOrderResult.InsufficientStock,
                        50042 => CreateOrderResult.DetailsRequiredForSubmit,
                        _ => CreateOrderResult.Invalid
                    };
                }
            }
            else
            {
                order.Status = OrderStatus.Pending;
                db.StatusHistories.Add(new StatusHistory
                {
                    DocumentType = "EXPORT_ORDER",
                    DocumentId = order.Id,
                    OldStatus = OrderStatus.Draft,
                    NewStatus = OrderStatus.Pending,
                    Reason = null,
                    ChangedBy = order.CreatedBy,
                    ChangedAt = now
                });
                db.AuditLogs.Add(new AuditLog
                {
                    UserId = order.CreatedBy,
                    Action = "SUBMIT",
                    Module = "EXPORT",
                    ReferenceId = order.Id,
                    Metadata = JsonSerializer.Serialize(new { code = order.Code, type = order.Type }),
                    CreatedAt = now
                });
                await db.SaveChangesAsync();
            }
        }

        await transaction.CommitAsync();
        return submitAfterCreate ? CreateOrderResult.CreatedAndSubmitted : CreateOrderResult.Created;
    }

    public async Task<CopyOrderResult> CopyAsync(int id, int userId, bool isImport, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        ImportOrder? copiedImport = null;
        ExportOrder? copiedExport = null;
        if (isImport)
        {
            var source = await db.ImportOrders.AsNoTracking().Include(o => o.ImportOrderDetails)
                .SingleOrDefaultAsync(o => o.Id == id);
            if (source is null) return CopyOrderResult.NotFound;
            if (!await SupplierIsActiveAsync(source.SupplierId)) return CopyOrderResult.SupplierUnavailable;
            var ids = source.ImportOrderDetails.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE")
                .ToDictionaryAsync(p => p.Id, p => p.HasExpiry);
            if (products.Count != ids.Length)
                return CopyOrderResult.ProductUnavailable;
            if (source.ImportOrderDetails.Any(d => products[d.ProductId] && d.ExpiryDate is null))
                return CopyOrderResult.ExpiryRequired;
            copiedImport = new ImportOrder
            {
                Code = NewCopyCode("PN"), SupplierId = source.SupplierId, CreatedBy = userId,
                ImportDate = today, Status = "DRAFT",
                ImportOrderDetails = source.ImportOrderDetails.Select(d => new ImportOrderDetail
                {
                    ProductId = d.ProductId, Quantity = d.Quantity, UnitPrice = d.UnitPrice,
                    ManufacturingDate = d.ManufacturingDate, ExpiryDate = d.ExpiryDate
                }).ToList()
            };
            db.ImportOrders.Add(copiedImport);
        }
        else
        {
            var source = await db.ExportOrders.AsNoTracking().Include(o => o.ExportOrderDetails)
                .SingleOrDefaultAsync(o => o.Id == id);
            if (source is null) return CopyOrderResult.NotFound;
            if (source.Type != "DELIVERY" && !canManage) return CopyOrderResult.Forbidden;
            var ids = source.ExportOrderDetails.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE")
                .Select(p => new { p.Id, p.ExportPrice }).ToDictionaryAsync(p => p.Id);
            if (products.Count != ids.Length) return CopyOrderResult.ProductUnavailable;
            if (!canManage && source.ExportOrderDetails.Any(d => d.UnitPrice != products[d.ProductId].ExportPrice))
                return CopyOrderResult.PriceNotAllowed;
            var stock = await db.Inventories.Where(i => ids.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
            if (!OrderStockPolicy.FitsAvailableStock(source.ExportOrderDetails.Select(d => (d.ProductId, d.Quantity)), stock))
                return CopyOrderResult.InsufficientStock;
            copiedExport = new ExportOrder
            {
                Code = NewCopyCode("PX"), Type = source.Type, Destination = source.Destination,
                Reason = source.Reason, CreatedBy = userId, ExportDate = today, Status = "DRAFT",
                ExportOrderDetails = source.ExportOrderDetails.Select(d => new ExportOrderDetail
                {
                    ProductId = d.ProductId, Quantity = d.Quantity, UnitPrice = d.UnitPrice
                }).ToList()
            };
            db.ExportOrders.Add(copiedExport);
        }
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = "COPY",
            Module = isImport ? "IMPORT" : "EXPORT",
            ReferenceId = isImport ? copiedImport!.Id : copiedExport!.Id,
            Metadata = isImport
                ? JsonSerializer.Serialize(new { code = copiedImport!.Code, sourceId = id })
                : JsonSerializer.Serialize(new { code = copiedExport!.Code, type = copiedExport.Type, sourceId = id })
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return CopyOrderResult.Created;
    }

    private static string NewCopyCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

    public async Task<AddDetailsResult> AddImportDetailsAsync(int id, List<AddImportDetailRequest> lines, bool canManage, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var order = await FindImportOrderForWrite(id).SingleOrDefaultAsync();
        if (order is null) return AddDetailsResult.NotFound;
        if (!OrderAccessPolicy.CanModify(order.CreatedBy, userId, canManage)) return AddDetailsResult.Forbidden;
        if (order.Status != "DRAFT") return AddDetailsResult.NotDraft;
        var ids = lines.Select(d => d.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE").ToDictionaryAsync(p => p.Id);
        if (products.Count != ids.Length) return AddDetailsResult.ProductUnavailable;
        if (lines.Any(d => products[d.ProductId].HasExpiry && d.ExpiryDate is null)) return AddDetailsResult.Invalid;
        db.ImportOrderDetails.AddRange(lines.Select(d => new ImportOrderDetail
        {
            ImportOrderId = id, ProductId = d.ProductId, Quantity = d.Quantity, UnitPrice = d.UnitPrice!.Value,
            ManufacturingDate = d.ManufacturingDate, ExpiryDate = d.ExpiryDate
        }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return AddDetailsResult.Added;
    }

    public async Task<AddDetailsResult> AddExportDetailsAsync(int id, List<AddExportDetailRequest> lines, bool canManage, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var order = await FindExportOrderForWrite(id).SingleOrDefaultAsync();
        if (order is null) return AddDetailsResult.NotFound;
        if (!OrderAccessPolicy.CanModify(order.CreatedBy, userId, canManage, order.Type != "DELIVERY"))
            return AddDetailsResult.Forbidden;
        if (order.Status != "DRAFT") return AddDetailsResult.NotDraft;
        var ids = lines.Select(d => d.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE").ToDictionaryAsync(p => p.Id);
        if (products.Count != ids.Length) return AddDetailsResult.ProductUnavailable;
        if (!canManage && lines.Any(d => d.UnitPrice.HasValue && d.UnitPrice != products[d.ProductId].ExportPrice))
            return AddDetailsResult.Forbidden;
        var stocks = await db.Inventories.Where(i => ids.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
        var existing = await db.ExportOrderDetails.Where(d => d.ExportOrderId == id && ids.Contains(d.ProductId))
            .GroupBy(d => d.ProductId).Select(g => new { Id = g.Key, Quantity = g.Sum(d => (long)d.Quantity) })
            .ToDictionaryAsync(g => g.Id, g => g.Quantity);
        if (lines.GroupBy(d => d.ProductId).Any(g =>
            g.Sum(d => (long)d.Quantity) + existing.GetValueOrDefault(g.Key) > stocks.GetValueOrDefault(g.Key)))
            return AddDetailsResult.InsufficientStock;
        db.ExportOrderDetails.AddRange(lines.Select(d => new ExportOrderDetail
        {
            ExportOrderId = id, ProductId = d.ProductId, Quantity = d.Quantity,
            UnitPrice = d.UnitPrice ?? products[d.ProductId].ExportPrice
        }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return AddDetailsResult.Added;
    }

    public async Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest request, bool canManage, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var order = await FindImportOrderForWrite(id).SingleOrDefaultAsync();
        if (order is null) return UpdateOrderResult.NotFound;
        if (!OrderAccessPolicy.CanModify(order.CreatedBy, userId, canManage) ||
            (request.SubmitAfterSave && !OrderAccessPolicy.CanSubmit(order.CreatedBy, userId, canManage)))
            return UpdateOrderResult.Forbidden;
        if (order.Status != OrderStatus.Draft) return UpdateOrderResult.NotDraft;
        // The parent lock serializes draft writers, including AddDetails.
        var details = await db.ImportOrderDetails.Where(d => d.ImportOrderId == id).ToListAsync();
        var lastStatusHistoryId = await GetLatestStatusHistoryIdAsync(id, "IMPORT_ORDER");
        if (request.Version != OrderDraftVersion.ForImport(order, details, lastStatusHistoryId))
            return UpdateOrderResult.Conflict;
        if (request.SupplierId != order.SupplierId && !await SupplierIsActiveAsync(request.SupplierId))
            return UpdateOrderResult.SupplierUnavailable;
        var byId = details.ToDictionary(d => d.Id);
        if (request.Details.Count == 0 && request.SubmitAfterSave) return UpdateOrderResult.Invalid;
        if (request.Details.Any(d => d.Id > 0 && !byId.ContainsKey(d.Id))) return UpdateOrderResult.Invalid;
        if (request.Details.Any(d => d.Quantity <= 0)) return UpdateOrderResult.InvalidQuantity;
        if (request.Details.Any(d => d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m)) return UpdateOrderResult.InvalidUnitPrice;
        var lines = request.Details.Select(d => (Input: d, Existing: byId.GetValueOrDefault(d.Id)))
            .Select(line => (line.Input, line.Existing, ProductId: line.Input.ProductId ?? line.Existing?.ProductId ?? 0)).ToList();
        if (lines.Any(line => line.ProductId <= 0)) return UpdateOrderResult.Invalid;
        var productIds = lines.Select(line => line.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (products.Count != productIds.Length) return UpdateOrderResult.ProductUnavailable;
        if (lines.Any(line => line.ProductId != line.Existing?.ProductId && products[line.ProductId].Status != "ACTIVE"))
            return UpdateOrderResult.ProductUnavailable;
        if (lines.Any(line => products[line.ProductId].HasExpiry && line.Input.ExpiryDate is null))
            return UpdateOrderResult.ExpiryRequired;
        if (request.Details.Any(d => d.ExpiryDate.HasValue && d.ManufacturingDate.HasValue && d.ExpiryDate <= d.ManufacturingDate)) return UpdateOrderResult.InvalidExpiryRange;
        order.SupplierId = request.SupplierId;
        order.ImportDate = request.ImportDate!.Value;
        var keepIds = request.Details.Where(d => d.Id > 0).Select(d => d.Id).ToHashSet();
        foreach (var detail in details.Where(d => !keepIds.Contains(d.Id)).ToList()) db.ImportOrderDetails.Remove(detail);
        foreach (var (item, existing, productId) in lines)
        {
            var detail = existing ?? new ImportOrderDetail { ImportOrderId = id };
            if (existing is null) db.ImportOrderDetails.Add(detail);
            detail.ProductId = productId;
            detail.Quantity = item.Quantity;
            detail.UnitPrice = item.UnitPrice;
            detail.ManufacturingDate = item.ManufacturingDate;
            detail.ExpiryDate = item.ExpiryDate;
        }
        if (userId is > 0)
        {
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "UPDATE",
                Module = "IMPORT",
                ReferenceId = order.Id,
                Metadata = JsonSerializer.Serialize(new { code = order.Code })
            });
        }
        await db.SaveChangesAsync();
        if (request.SubmitAfterSave)
        {
            var submitted = await SubmitDraftAsync(id, userId, isImport: true);
            if (submitted != SubmitOrderResult.Submitted) return UpdateAfterSubmitFailure(submitted);
        }
        await transaction.CommitAsync();
        return UpdateOrderResult.Updated;
    }

    public async Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest request, bool canManage, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var order = await FindExportOrderForWrite(id).SingleOrDefaultAsync();
        if (order is null) return UpdateOrderResult.NotFound;
        var isDamaged = order.Type != "DELIVERY";
        if (!OrderAccessPolicy.CanModify(order.CreatedBy, userId, canManage, isDamaged) ||
            (request.SubmitAfterSave && !OrderAccessPolicy.CanSubmit(order.CreatedBy, userId, canManage, isDamaged)))
            return UpdateOrderResult.Forbidden;
        if (order.Status != OrderStatus.Draft) return UpdateOrderResult.NotDraft;
        var details = await db.ExportOrderDetails.Where(d => d.ExportOrderId == id).ToDictionaryAsync(d => d.Id);
        var lastStatusHistoryId = await GetLatestStatusHistoryIdAsync(id, "EXPORT_ORDER");
        if (request.Version != OrderDraftVersion.ForExport(order, details.Values, lastStatusHistoryId))
            return UpdateOrderResult.Conflict;
        var orderType = order.Type;
        if (!string.IsNullOrWhiteSpace(request.Type) && !string.Equals(request.Type, order.Type, StringComparison.OrdinalIgnoreCase))
        {
            var newType = request.Type.Trim().ToUpperInvariant();
            if (!canManage || (order.Type == "DELIVERY") != (newType == "DELIVERY") || newType is not ("DELIVERY" or "DAMAGE" or "EXPIRED")) return UpdateOrderResult.Forbidden;
            orderType = newType;
        }
        var destination = request.Destination?.Trim();
        var reason = request.Reason?.Trim();
        if (orderType == "DELIVERY")
        {
            if (string.IsNullOrWhiteSpace(destination)) return UpdateOrderResult.DestinationRequired;
        }
        else if (string.IsNullOrWhiteSpace(reason))
        {
            return UpdateOrderResult.ReasonRequired;
        }
        if (request.Details.Count == 0 && request.SubmitAfterSave) return UpdateOrderResult.Invalid;
        if (request.Details.Any(d => d.Id > 0 && !details.ContainsKey(d.Id))) return UpdateOrderResult.Invalid;
        if (request.Details.Any(d => d.Quantity <= 0)) return UpdateOrderResult.InvalidQuantity;
        if (request.Details.Any(d => d.UnitPrice < 0 || d.UnitPrice > 9999999999999.99m)) return UpdateOrderResult.InvalidUnitPrice;
        var lines = request.Details.Select(d => (Input: d, Existing: details.GetValueOrDefault(d.Id)))
            .Select(line => (line.Input, line.Existing, ProductId: line.Input.ProductId ?? line.Existing?.ProductId ?? 0)).ToList();
        if (lines.Any(line => line.ProductId <= 0)) return UpdateOrderResult.Invalid;
        var productIds = lines.Select(line => line.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (products.Count != productIds.Length) return UpdateOrderResult.ProductUnavailable;
        if (lines.Any(line => line.ProductId != line.Existing?.ProductId && products[line.ProductId].Status != "ACTIVE"))
            return UpdateOrderResult.ProductUnavailable;
        if (!canManage && lines.Any(line => line.Existing is not null &&
            line.ProductId == line.Existing.ProductId && line.Input.UnitPrice != line.Existing.UnitPrice))
            return UpdateOrderResult.Forbidden;
        var stock = await db.Inventories.Where(i => productIds.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
        if (!OrderStockPolicy.FitsAvailableStock(lines.Select(line => (line.ProductId, line.Input.Quantity)), stock))
            return UpdateOrderResult.InsufficientStock;
        order.Type = orderType;
        order.ExportDate = request.ExportDate!.Value;
        order.Destination = order.Type == "DELIVERY" ? destination : null;
        order.Reason = order.Type == "DELIVERY" ? null : reason;
        var keepIds = request.Details.Where(d => d.Id > 0).Select(d => d.Id).ToHashSet();
        foreach (var detail in details.Values.Where(d => !keepIds.Contains(d.Id)).ToList()) db.ExportOrderDetails.Remove(detail);
        foreach (var (item, existing, productId) in lines)
        {
            var detail = existing ?? new ExportOrderDetail { ExportOrderId = id };
            if (existing is null) db.ExportOrderDetails.Add(detail);
            detail.UnitPrice = canManage ? item.UnitPrice
                : existing?.ProductId == productId ? existing.UnitPrice : products[productId].ExportPrice;
            detail.ProductId = productId;
            detail.Quantity = item.Quantity;
        }
        if (userId is > 0)
        {
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "UPDATE",
                Module = "EXPORT",
                ReferenceId = order.Id,
                Metadata = JsonSerializer.Serialize(new { code = order.Code, type = order.Type })
            });
        }
        await db.SaveChangesAsync();
        if (request.SubmitAfterSave)
        {
            var submitted = await SubmitDraftAsync(id, userId, isImport: false);
            if (submitted != SubmitOrderResult.Submitted) return UpdateAfterSubmitFailure(submitted);
        }
        await transaction.CommitAsync();
        return UpdateOrderResult.Updated;
    }

    public async Task<DeleteOrderResult> DeleteDraftAsync(int id, bool isImport, bool canManage, int userId, string? version)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var import = isImport
            ? await FindImportOrderForWrite(id).SingleOrDefaultAsync()
            : null;
        var export = !isImport
            ? await FindExportOrderForWrite(id).SingleOrDefaultAsync()
            : null;
        if (import is null && export is null) return DeleteOrderResult.NotFound;
        if (!OrderAccessPolicy.CanModify(import?.CreatedBy ?? export!.CreatedBy, userId, canManage, export is not null && export.Type != "DELIVERY"))
            return DeleteOrderResult.Forbidden;
        var status = isImport ? import!.Status : export!.Status;
        var orderCode = isImport ? import!.Code : export!.Code;
        var exportType = export?.Type;
        var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
        var hasHistory = await db.StatusHistories.AnyAsync(h => h.DocumentType == documentType && h.DocumentId == id &&
            (h.NewStatus != OrderStatus.Draft || (h.OldStatus != null && h.OldStatus != OrderStatus.Draft)));
        if (!OrderStatus.CanDeleteDraft(status, hasHistory)) return DeleteOrderResult.NotDeletable;
        if (!await MatchesDraftVersionAsync(import, export, version)) return DeleteOrderResult.Conflict;

        // Delete details while the parent is still present for the database's draft-only triggers.
        if (isImport)
        {
            var details = db.ImportOrderDetails.Where(d => d.ImportOrderId == id);
            if (db.Database.IsSqlServer()) await details.ExecuteDeleteAsync();
            else db.ImportOrderDetails.RemoveRange(await details.ToListAsync());
            db.ImportOrders.Remove(import!);
        }
        else
        {
            var details = db.ExportOrderDetails.Where(d => d.ExportOrderId == id);
            if (db.Database.IsSqlServer()) await details.ExecuteDeleteAsync();
            else db.ExportOrderDetails.RemoveRange(await details.ToListAsync());
            db.ExportOrders.Remove(export!);
        }
        if (userId is > 0)
        {
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "DELETE_DRAFT",
                Module = isImport ? "IMPORT" : "EXPORT",
                ReferenceId = id,
                Metadata = isImport
                    ? JsonSerializer.Serialize(new { code = orderCode })
                    : JsonSerializer.Serialize(new { code = orderCode, type = exportType })
            });
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return DeleteOrderResult.Deleted;
    }

    public async Task<SubmitOrderResult> SubmitAsync(int id, int userId, bool isImport, bool canManage, string? version)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var import = isImport ? await FindImportOrderForWrite(id).SingleOrDefaultAsync() : null;
        var export = !isImport ? await FindExportOrderForWrite(id).SingleOrDefaultAsync() : null;
        if (import is null && export is null) return SubmitOrderResult.NotFound;
        if (!OrderAccessPolicy.CanSubmit(import?.CreatedBy ?? export!.CreatedBy, userId, canManage, export is not null && export.Type != "DELIVERY"))
            return SubmitOrderResult.Forbidden;
        if (!OrderStatus.CanTransition(import?.Status ?? export!.Status, OrderStatus.Pending)) return SubmitOrderResult.NotDraft;
        if (!await MatchesDraftVersionAsync(import, export, version)) return SubmitOrderResult.Conflict;

        var result = await SubmitDraftAsync(id, userId, isImport);
        if (result == SubmitOrderResult.Submitted) await transaction.CommitAsync();
        return result;
    }

    private async Task<bool> MatchesDraftVersionAsync(ImportOrder? import, ExportOrder? export, string? version)
    {
        if (string.IsNullOrEmpty(version)) return false;
        if (import is not null)
        {
            var details = await db.ImportOrderDetails.AsNoTracking().Where(d => d.ImportOrderId == import.Id).ToListAsync();
            return version == OrderDraftVersion.ForImport(import, details, await GetLatestStatusHistoryIdAsync(import.Id, "IMPORT_ORDER"));
        }

        var exportDetails = await db.ExportOrderDetails.AsNoTracking().Where(d => d.ExportOrderId == export!.Id).ToListAsync();
        return version == OrderDraftVersion.ForExport(export!, exportDetails, await GetLatestStatusHistoryIdAsync(export!.Id, "EXPORT_ORDER"));
    }

    // The caller holds the draft lock. Update must save its details as Draft
    // before the procedure changes the status and writes history.
    private async Task<SubmitOrderResult> SubmitDraftAsync(int id, int userId, bool isImport)
    {
        try
        {
            // First stock check: aggregate all lines by product immediately before
            // submission. Submission never reserves or decrements inventory; the
            // approval procedure performs the authoritative second check under lock.
            if (!isImport)
            {
                var requested = await db.ExportOrderDetails
                    .Where(d => d.ExportOrderId == id)
                    .GroupBy(d => d.ProductId)
                    .Select(g => new { ProductId = g.Key, Quantity = g.Sum(d => (long)d.Quantity) })
                    .ToListAsync();
                if (requested.Count > 0)
                {
                    var productIds = requested.Select(line => line.ProductId).ToArray();
                    var available = await db.Inventories
                        .Where(i => productIds.Contains(i.ProductId))
                        .ToDictionaryAsync(i => i.ProductId, i => (long)i.Quantity);
                    if (requested.Any(line => line.Quantity > available.GetValueOrDefault(line.ProductId)))
                        return SubmitOrderResult.InsufficientStock;
                }
            }

            if (isImport)
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_import_order @id={id}, @user_id={userId}");
            else
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_export_order @id={id}, @user_id={userId}");

            return SubmitOrderResult.Submitted;
        }
        catch (SqlException ex) when (ex.Number is 50040 or 50043 or 50041 or 50042 or 50034)
        {
            return ex.Number switch
            {
                50040 or 50043 => SubmitOrderResult.NotFound,
                50041 => SubmitOrderResult.NotDraft,
                50042 => SubmitOrderResult.Empty,
                _ => SubmitOrderResult.InsufficientStock
            };
        }
    }

    private UpdateOrderResult UpdateAfterSubmitFailure(SubmitOrderResult result)
    {
        db.ChangeTracker.Clear();
        return result switch
        {
            SubmitOrderResult.NotFound => UpdateOrderResult.NotFound,
            SubmitOrderResult.NotDraft => UpdateOrderResult.NotDraft,
            SubmitOrderResult.InsufficientStock => UpdateOrderResult.InsufficientStock,
            _ => UpdateOrderResult.Invalid
        };
    }

    private IQueryable<ImportOrder> FindImportOrderForWrite(int id) => db.Database.IsSqlServer()
        ? db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
        : db.ImportOrders.Where(o => o.Id == id);

    private IQueryable<ExportOrder> FindExportOrderForWrite(int id) => db.Database.IsSqlServer()
        ? db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
        : db.ExportOrders.Where(o => o.Id == id);

    public async Task<RejectOrderResult> RejectAsync(int id, int userId, bool isImport, string reason)
    {
        try
        {
            var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_reject_order @doc={documentType}, @id={id}, @user_id={userId}, @reason={reason}");
            return RejectOrderResult.Rejected;
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50048 or 50050 or 50051)
        {
            return ex.Number switch
            {
                50001 => RejectOrderResult.Forbidden,
                50048 => RejectOrderResult.InvalidReason,
                50050 => RejectOrderResult.NotFound,
                _ => RejectOrderResult.NotPending
            };
        }
    }

    public async Task<ReopenOrderResult> ReopenAsync(int id, int userId, bool isImport, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var order = isImport
                ? await FindImportOrderForWrite(id)
                    .Select(o => new { o.CreatedBy, o.Code, o.Status, Type = "IMPORT" }).SingleOrDefaultAsync()
                : await FindExportOrderForWrite(id)
                    .Select(o => new { o.CreatedBy, o.Code, o.Status, o.Type }).SingleOrDefaultAsync();
            if (order is null) return ReopenOrderResult.NotFound;
            if (!OrderAccessPolicy.CanModify(order.CreatedBy, userId, canManage, !isImport && order.Type != "DELIVERY"))
                return ReopenOrderResult.Forbidden;
            if (!OrderStatus.CanTransition(order.Status, OrderStatus.Draft)) return ReopenOrderResult.NotRejected;
            var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_reopen_order @doc={documentType}, @id={id}, @user_id={userId}");
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "REOPEN",
                Module = isImport ? "IMPORT" : "EXPORT",
                ReferenceId = id,
                Metadata = isImport
                    ? JsonSerializer.Serialize(new { code = order.Code })
                    : JsonSerializer.Serialize(new { code = order.Code, type = order.Type })
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return ReopenOrderResult.Reopened;
        }
        catch (SqlException ex) when (ex.Number is 50050 or 50052)
        {
            return ex.Number == 50050 ? ReopenOrderResult.NotFound : ReopenOrderResult.NotRejected;
        }
    }

    public async Task<CancelOrderResult> CancelAsync(int id, int userId, bool isImport, string reason)
    {
        try
        {
            var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_cancel_order @doc={documentType}, @id={id}, @user_id={userId}, @reason={reason}");
            return CancelOrderResult.Cancelled;
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50050 or 50053 or 50055 or 50032 or 50033)
        {
            return ex.Number switch
            {
                50001 => CancelOrderResult.Forbidden,
                50050 => CancelOrderResult.NotFound,
                50053 => CancelOrderResult.InvalidReason,
                50055 => CancelOrderResult.NotApproved,
                50032 => CancelOrderResult.InsufficientStock,
                _ => CancelOrderResult.InventoryUnavailable
            };
        }
    }

    public async Task<ApproveOrderResult> ApproveAsync(int id, int userId, bool isImport)
    {
        try
        {
            // The procedures lock the order and inventory, then perform the second
            // stock check, update stock, write StockMovement, and change status
            // atomically for DELIVERY, DAMAGE, and EXPIRED export orders.
            if (isImport)
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_approve_import_order @id={id}, @user_id={userId}");
            else
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_approve_export_order @id={id}, @user_id={userId}");
            return ApproveOrderResult.Approved;
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50040 or 50043 or 50047 or 50032 or 50033)
        {
            return ex.Number switch
            {
                50001 => ApproveOrderResult.Forbidden,
                50040 or 50043 => ApproveOrderResult.NotFound,
                50047 => ApproveOrderResult.NotPending,
                50032 => ApproveOrderResult.InsufficientStock,
                _ => ApproveOrderResult.InventoryUnavailable
            };
        }
    }
}
