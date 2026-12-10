using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Data;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class OrderRepository(WarehouseDbContext db)
{
    public async Task<(bool Exists, bool Restricted)> GetHistoryAccessAsync(int id, bool isImport)
    {
        if (isImport)
            return (await db.ImportOrders.AsNoTracking().AnyAsync(o => o.Id == id), false);

        var type = await db.ExportOrders.AsNoTracking().Where(o => o.Id == id)
            .Select(o => o.Type).SingleOrDefaultAsync();
        return (type is not null, type is not null && type != "DELIVERY");
    }

    public Task<List<StatusHistory>> GetStatusHistoryAsync(int id, bool isImport) =>
        db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == (isImport ? "IMPORT_ORDER" : "EXPORT_ORDER") && h.DocumentId == id)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).ToListAsync();

    public Task<List<VImportOrderTotal>> GetImportTotalsAsync() =>
        db.VImportOrderTotals.AsNoTracking().OrderByDescending(o => o.Id).ToListAsync();

    public Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged) =>
        db.VExportOrderTotals.AsNoTracking()
            .Where(o => damaged ? o.Type == "DAMAGE" || o.Type == "EXPIRED" : o.Type == "DELIVERY")
            .OrderByDescending(o => o.Id).ToListAsync();

    public async Task<ImportOrderPageData> GetImportPageDataAsync()
    {
        var suppliers = await db.Suppliers.AsNoTracking()
            .Where(s => s.Status == "ACTIVE")
            .OrderBy(s => s.Name)
            .Select(s => new OrderSupplierOption { Id = s.Id, Name = s.Name })
            .ToListAsync();

        var products = await GetActiveProductOptionsAsync();

        var nonDeletableIds = (await db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == "IMPORT_ORDER" &&
                (h.NewStatus != "DRAFT" || (h.OldStatus != null && h.OldStatus != "DRAFT")))
            .Select(h => h.DocumentId)
            .Distinct()
            .ToListAsync()).ToHashSet();

        var orders = await db.ImportOrders.AsNoTracking()
            .Select(o => new
            {
                o.Id,
                o.CreatedBy,
                o.Status,
                CreatedByName = o.CreatedByNavigation.FullName,
                o.RejectionReason,
                Details = o.ImportOrderDetails
                    .OrderBy(d => d.Id)
                    .Select(d => new ImportOrderDetailView
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        Sku = d.Product.Sku,
                        UnitName = d.Product.Unit.Name,
                        Quantity = d.Quantity,
                        UnitPrice = d.UnitPrice,
                        ManufacturingDate = d.ManufacturingDate,
                        ExpiryDate = d.ExpiryDate,
                        HasExpiry = d.Product.HasExpiry
                    })
                    .ToList()
            })
            .ToListAsync();

        return new ImportOrderPageData
        {
            Suppliers = suppliers,
            Products = products,
            OrdersById = orders.ToDictionary(
                o => o.Id,
                o => new ImportOrderExtraView
                {
                    Id = o.Id,
                    CreatedBy = o.CreatedBy,
                    CreatedByName = o.CreatedByName,
                    RejectionReason = o.RejectionReason,
                    CanDelete = o.Status == OrderStatus.Draft && !nonDeletableIds.Contains(o.Id),
                    Details = o.Details
                })
        };
    }

    public async Task<ExportOrderPageData> GetExportPageDataAsync(bool damaged)
    {
        var products = await GetActiveProductOptionsAsync();

        var nonDeletableIds = (await db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == "EXPORT_ORDER" &&
                (h.NewStatus != "DRAFT" || (h.OldStatus != null && h.OldStatus != "DRAFT")))
            .Select(h => h.DocumentId)
            .Distinct()
            .ToListAsync()).ToHashSet();

        var orders = await db.ExportOrders.AsNoTracking()
            .Where(o => damaged ? o.Type == "DAMAGE" || o.Type == "EXPIRED" : o.Type == "DELIVERY")
            .Select(o => new
            {
                o.Id,
                o.CreatedBy,
                o.Status,
                CreatedByName = o.CreatedByNavigation.FullName,
                o.Reason,
                o.RejectionReason,
                Details = o.ExportOrderDetails
                    .OrderBy(d => d.Id)
                    .Select(d => new ExportOrderDetailView
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        Sku = d.Product.Sku,
                        UnitName = d.Product.Unit.Name,
                        Quantity = d.Quantity,
                        UnitPrice = d.UnitPrice,
                        AvailableStock = d.Product.Inventory != null ? d.Product.Inventory.Quantity : 0
                    })
                    .ToList()
            })
            .ToListAsync();

        return new ExportOrderPageData
        {
            Products = products,
            OrdersById = orders.ToDictionary(
                o => o.Id,
                o => new ExportOrderExtraView
                {
                    Id = o.Id,
                    CreatedBy = o.CreatedBy,
                    CreatedByName = o.CreatedByName,
                    Reason = o.Reason,
                    RejectionReason = o.RejectionReason,
                    CanDelete = o.Status == OrderStatus.Draft && !nonDeletableIds.Contains(o.Id),
                    Details = o.Details
                })
        };
    }

    private Task<List<OrderProductOption>> GetActiveProductOptionsAsync() =>
        db.Products.AsNoTracking()
            .Where(p => p.Status == "ACTIVE")
            .OrderBy(p => p.Name)
            .Select(p => new OrderProductOption
            {
                Id = p.Id,
                Sku = p.Sku,
                Name = p.Name,
                UnitName = p.Unit.Name,
                CostPrice = p.CostPrice,
                ExportPrice = p.ExportPrice,
                HasExpiry = p.HasExpiry,
                AvailableStock = p.Inventory != null ? p.Inventory.Quantity : 0
            })
            .ToListAsync();

    public async Task<CreateDraftOrderResult> CreateImportWithDetailsAsync(ImportOrder order, List<AddImportDetailRequest> lines)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (!await SupplierIsActiveAsync(order.SupplierId))
            return CreateDraftOrderResult.SupplierUnavailable;

        if (lines.Count > 0)
        {
            var ids = lines.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE").ToDictionaryAsync(p => p.Id);
            if (products.Count != ids.Length)
                return CreateDraftOrderResult.ProductUnavailable;
            if (lines.Any(d => products[d.ProductId].HasExpiry && d.ExpiryDate is null))
                return CreateDraftOrderResult.Invalid;

            foreach (var d in lines)
            {
                order.ImportOrderDetails.Add(new ImportOrderDetail
                {
                    ProductId = d.ProductId,
                    Quantity = d.Quantity,
                    UnitPrice = d.UnitPrice!.Value,
                    ManufacturingDate = d.ManufacturingDate,
                    ExpiryDate = d.ExpiryDate
                });
            }
        }

        db.ImportOrders.Add(order);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return CreateDraftOrderResult.Created;
    }

    public async Task<CreateDraftOrderResult> CreateExportWithDetailsAsync(ExportOrder order, List<AddExportDetailRequest> lines, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        if (lines.Count > 0)
        {
            var ids = lines.Select(d => d.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => ids.Contains(p.Id) && p.Status == "ACTIVE").ToDictionaryAsync(p => p.Id);
            if (products.Count != ids.Length)
                return CreateDraftOrderResult.ProductUnavailable;
            if (!canManage && lines.Any(d => d.UnitPrice.HasValue && d.UnitPrice != products[d.ProductId].ExportPrice))
                return CreateDraftOrderResult.Forbidden;

            var stocks = await db.Inventories.Where(i => ids.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
            if (!OrderStockPolicy.FitsAvailableStock(lines.Select(d => (d.ProductId, d.Quantity)), stocks))
                return CreateDraftOrderResult.InsufficientStock;

            foreach (var d in lines)
            {
                order.ExportOrderDetails.Add(new ExportOrderDetail
                {
                    ProductId = d.ProductId,
                    Quantity = d.Quantity,
                    UnitPrice = d.UnitPrice ?? products[d.ProductId].ExportPrice
                });
            }
        }

        db.ExportOrders.Add(order);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return CreateDraftOrderResult.Created;
    }

    public Task<bool> SupplierIsActiveAsync(int id) =>
        db.Suppliers.AnyAsync(s => s.Id == id && s.Status == "ACTIVE");

    public async Task<string?> CreateEntryAsync(OrderEntryRequest request, int userId, bool isImport)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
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
        if (isImport)
            db.ImportOrders.Add(new ImportOrder { Code = NewCopyCode("PN"), SupplierId = request.SupplierId,
                CreatedBy = userId, ImportDate = today, Status = "DRAFT", ImportOrderDetails = [new ImportOrderDetail {
                    ProductId = product.Id, Quantity = request.Quantity, UnitPrice = request.UnitPrice!.Value, ExpiryDate = request.ExpiryDate }] });
        else
            db.ExportOrders.Add(new ExportOrder { Code = request.Code!.Trim(), Type = "DELIVERY", Destination = request.Destination!.Trim(),
                CreatedBy = userId, ExportDate = request.ExportDate!.Value, Status = "DRAFT", ExportOrderDetails = [new ExportOrderDetail {
                    ProductId = product.Id, Quantity = request.Quantity, UnitPrice = product.ExportPrice }] });
        try
        {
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
        db.ImportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_import_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.Entry(order).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<bool> CreateExportAsync(ExportOrder order)
    {
        db.ExportOrders.Add(order);
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            (sql.Number == 2601 || sql.Number == 2627) &&
            sql.Message.Contains("uq_export_orders_code", StringComparison.OrdinalIgnoreCase))
        {
            db.Entry(order).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<CopyOrderResult> CopyAsync(int id, int userId, bool isImport, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        if (isImport)
        {
            var source = await db.ImportOrders.AsNoTracking().Include(o => o.ImportOrderDetails)
                .SingleOrDefaultAsync(o => o.Id == id);
            if (source is null) return CopyOrderResult.NotFound;
            if (!await SupplierIsActiveAsync(source.SupplierId)) return CopyOrderResult.SupplierUnavailable;
            var ids = source.ImportOrderDetails.Select(d => d.ProductId).Distinct().ToArray();
            if (await db.Products.CountAsync(p => ids.Contains(p.Id) && p.Status == "ACTIVE") != ids.Length)
                return CopyOrderResult.ProductUnavailable;
            db.ImportOrders.Add(new ImportOrder
            {
                Code = NewCopyCode("PN"), SupplierId = source.SupplierId, CreatedBy = userId,
                ImportDate = today, Status = "DRAFT",
                ImportOrderDetails = source.ImportOrderDetails.Select(d => new ImportOrderDetail
                {
                    ProductId = d.ProductId, Quantity = d.Quantity, UnitPrice = d.UnitPrice,
                    ManufacturingDate = d.ManufacturingDate, ExpiryDate = d.ExpiryDate
                }).ToList()
            });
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
            db.ExportOrders.Add(new ExportOrder
            {
                Code = NewCopyCode("PX"), Type = source.Type, Destination = source.Destination,
                Reason = source.Reason, CreatedBy = userId, ExportDate = today, Status = "DRAFT",
                ExportOrderDetails = source.ExportOrderDetails.Select(d => new ExportOrderDetail
                {
                    ProductId = d.ProductId, Quantity = d.Quantity, UnitPrice = d.UnitPrice
                }).ToList()
            });
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return CopyOrderResult.Created;
    }

    private static string NewCopyCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

    public async Task<AddDetailsResult> AddImportDetailsAsync(int id, List<AddImportDetailRequest> lines)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var order = await db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync();
        if (order is null) return AddDetailsResult.NotFound;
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

    public async Task<AddDetailsResult> AddExportDetailsAsync(int id, List<AddExportDetailRequest> lines, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var order = await db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync();
        if (order is null) return AddDetailsResult.NotFound;
        if (order.Type != "DELIVERY" && !canManage) return AddDetailsResult.Forbidden;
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

    public async Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var order = await db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync();
        if (order is null) return UpdateOrderResult.NotFound;
        if (order.Status != "DRAFT") return UpdateOrderResult.NotDraft;
        if (!await SupplierIsActiveAsync(request.SupplierId)) return UpdateOrderResult.Invalid;
        var details = await db.ImportOrderDetails.Include(d => d.Product).Where(d => d.ImportOrderId == id).ToListAsync();
        var byId = details.ToDictionary(d => d.Id);
        if (request.Details.Any(d => !byId.ContainsKey(d.Id))) return UpdateOrderResult.Invalid;
        if (request.Details.Any(d => byId[d.Id].Product.HasExpiry && d.ExpiryDate is null)) return UpdateOrderResult.Invalid;
        order.SupplierId = request.SupplierId;
        order.ImportDate = request.ImportDate!.Value;
        foreach (var item in request.Details)
        {
            var detail = byId[item.Id];
            detail.Quantity = item.Quantity;
            detail.UnitPrice = item.UnitPrice;
            detail.ManufacturingDate = item.ManufacturingDate;
            detail.ExpiryDate = item.ExpiryDate;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return UpdateOrderResult.Updated;
    }

    public async Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest request, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var order = await db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync();
        if (order is null) return UpdateOrderResult.NotFound;
        if (order.Type != "DELIVERY" && !canManage) return UpdateOrderResult.Forbidden;
        if (order.Status != "DRAFT") return UpdateOrderResult.NotDraft;
        var destination = request.Destination?.Trim();
        var reason = request.Reason?.Trim();
        if (order.Type == "DELIVERY" ? string.IsNullOrWhiteSpace(destination) : string.IsNullOrWhiteSpace(reason))
            return UpdateOrderResult.Invalid;
        var details = await db.ExportOrderDetails.Where(d => d.ExportOrderId == id).ToDictionaryAsync(d => d.Id);
        if (request.Details.Any(d => !details.ContainsKey(d.Id))) return UpdateOrderResult.Invalid;
        if (!canManage && request.Details.Any(d => details[d.Id].UnitPrice != d.UnitPrice)) return UpdateOrderResult.Forbidden;
        var updatedQuantities = request.Details.ToDictionary(d => d.Id, d => d.Quantity);
        var productIds = details.Values.Select(d => d.ProductId).Distinct().ToArray();
        if (await db.Products.CountAsync(p => productIds.Contains(p.Id) && p.Status == "ACTIVE") != productIds.Length)
            return UpdateOrderResult.ProductUnavailable;
        var stock = await db.Inventories.Where(i => productIds.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
        if (!OrderStockPolicy.FitsAvailableStock(details.Values.Select(d => (d.ProductId, updatedQuantities.GetValueOrDefault(d.Id, d.Quantity))), stock))
            return UpdateOrderResult.InsufficientStock;
        order.ExportDate = request.ExportDate!.Value;
        order.Destination = order.Type == "DELIVERY" ? destination : null;
        order.Reason = order.Type == "DELIVERY" ? null : reason;
        foreach (var item in request.Details)
        {
            details[item.Id].Quantity = item.Quantity;
            details[item.Id].UnitPrice = item.UnitPrice;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return UpdateOrderResult.Updated;
    }

    public async Task<DeleteOrderResult> DeleteDraftAsync(int id, bool isImport, bool canManage)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var import = isImport
            ? await db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync()
            : null;
        var export = !isImport
            ? await db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}").SingleOrDefaultAsync()
            : null;
        if (import is null && export is null) return DeleteOrderResult.NotFound;
        if (export is not null && export.Type != "DELIVERY" && !canManage) return DeleteOrderResult.Forbidden;
        var status = isImport ? import!.Status : export!.Status;
        var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
        var hasHistory = await db.StatusHistories.AnyAsync(h => h.DocumentType == documentType && h.DocumentId == id &&
            (h.NewStatus != "DRAFT" || (h.OldStatus != null && h.OldStatus != "DRAFT")));
        if (status != "DRAFT" || hasHistory) return DeleteOrderResult.NotDeletable;

        // Delete details while the parent is still present for the database's draft-only triggers.
        if (isImport)
        {
            await db.ImportOrderDetails.Where(d => d.ImportOrderId == id).ExecuteDeleteAsync();
            db.ImportOrders.Remove(import!);
        }
        else
        {
            await db.ExportOrderDetails.Where(d => d.ExportOrderId == id).ExecuteDeleteAsync();
            db.ExportOrders.Remove(export!);
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return DeleteOrderResult.Deleted;
    }

    public async Task<SubmitOrderResult> SubmitAsync(int id, int userId, bool isImport)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var order = isImport
                ? await db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
                    .Select(o => new { o.CreatedBy, o.Status }).SingleOrDefaultAsync()
                : await db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
                    .Select(o => new { o.CreatedBy, o.Status }).SingleOrDefaultAsync();
            if (order is null) return SubmitOrderResult.NotFound;
            if (order.CreatedBy != userId) return SubmitOrderResult.Forbidden;
            if (!OrderStatus.CanTransition(order.Status, OrderStatus.Pending)) return SubmitOrderResult.NotDraft;

            if (isImport)
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_import_order @id={id}, @user_id={userId}");
            else
                await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_submit_export_order @id={id}, @user_id={userId}");

            await transaction.CommitAsync();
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
                ? await db.ImportOrders.FromSqlInterpolated($"SELECT * FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
                    .Select(o => new { o.Status, Type = "IMPORT" }).SingleOrDefaultAsync()
                : await db.ExportOrders.FromSqlInterpolated($"SELECT * FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = {id}")
                    .Select(o => new { o.Status, o.Type }).SingleOrDefaultAsync();
            if (order is null) return ReopenOrderResult.NotFound;
            if (!isImport && order.Type != "DELIVERY" && !canManage) return ReopenOrderResult.Forbidden;
            if (!OrderStatus.CanTransition(order.Status, OrderStatus.Draft)) return ReopenOrderResult.NotRejected;
            var documentType = isImport ? "IMPORT_ORDER" : "EXPORT_ORDER";
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.sp_reopen_order @doc={documentType}, @id={id}, @user_id={userId}");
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
