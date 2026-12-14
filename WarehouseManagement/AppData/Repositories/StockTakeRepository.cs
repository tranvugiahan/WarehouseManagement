using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class StockTakeRepository(WarehouseDbContext db) : IStockTakeStore
{
    private IQueryable<StockTake> BuildFilteredQuery(StockTakeFilterRequest filter, bool includeStatus)
    {
        var query = db.StockTakes.AsNoTracking();

        if (includeStatus && !string.IsNullOrEmpty(filter.Status))
        {
            var status = filter.Status;
            query = query.Where(x => x.Status == status);
        }

        var (fromInclusive, toExclusive) = AuditLogPolicy.GetGmt7DateBounds(filter.FromDate, filter.ToDate);
        if (fromInclusive.HasValue)
        {
            var start = fromInclusive.Value;
            query = query.Where(x => x.CreatedAt >= start);
        }

        if (toExclusive.HasValue)
        {
            var endExclusive = toExclusive.Value;
            query = query.Where(x => x.CreatedAt < endExclusive);
        }

        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var keyword = filter.Keyword.ToLower();
            query = query.Where(x =>
                x.Code.ToLower().Contains(keyword) ||
                x.CreatedByNavigation.FullName.ToLower().Contains(keyword) ||
                x.CreatedByNavigation.Username.ToLower().Contains(keyword) ||
                (x.ApprovedByNavigation != null && (
                    x.ApprovedByNavigation.FullName.ToLower().Contains(keyword) ||
                    x.ApprovedByNavigation.Username.ToLower().Contains(keyword))));
        }

        return query;
    }

    public async Task<StockTakeStatusCounts> GetStatusCountsAsync(StockTakeFilterRequest filter)
    {
        var grouped = await BuildFilteredQuery(filter, includeStatus: false)
            .GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        var draft = 0;
        var pending = 0;
        var approved = 0;
        var rejected = 0;
        var total = 0;

        foreach (var item in grouped)
        {
            total += item.Count;
            switch ((item.Status ?? string.Empty).Trim().ToUpperInvariant())
            {
                case OrderStatus.Draft:
                    draft += item.Count;
                    break;
                case OrderStatus.Pending:
                    pending += item.Count;
                    break;
                case OrderStatus.Approved:
                    approved += item.Count;
                    break;
                case OrderStatus.Rejected:
                    rejected += item.Count;
                    break;
            }
        }

        return new StockTakeStatusCounts
        {
            All = total,
            Draft = draft,
            Pending = pending,
            Approved = approved,
            Rejected = rejected
        };
    }

    public async Task<List<StockTakeListItemViewModel>> GetListAsync(StockTakeFilterRequest filter, int skip = 0, int? take = null)
    {
        IQueryable<StockTake> query = BuildFilteredQuery(filter, includeStatus: true)
            .OrderBy(x => x.Status == OrderStatus.Draft ? 0 : x.Status == OrderStatus.Pending ? 1 :
                x.Status == OrderStatus.Approved ? 2 : x.Status == OrderStatus.Rejected ? 3 :
                x.Status == OrderStatus.Cancelled ? 5 : 4)
            .ThenByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id);
        if (take.HasValue)
            query = query.Skip(skip).Take(take.Value);

        var rows = await query
            .Select(x => new
            {
                x.Id,
                x.Code,
                x.Status,
                x.CreatedBy,
                CreatedByName = x.CreatedByNavigation.FullName,
                x.CreatedAt,
                x.ApprovedBy,
                ApprovedByName = x.ApprovedByNavigation != null ? x.ApprovedByNavigation.FullName : null,
                x.RejectionReason,
                TotalItems = x.StockTakeDetails.Count(),
                CountedItems = x.StockTakeDetails.Count(d => d.ActualQuantity != null),
                DiscrepancyItems = x.StockTakeDetails.Count(d => d.ActualQuantity != null && d.ActualQuantity != d.SystemQuantity),
                NetDifference = x.StockTakeDetails
                    .Where(d => d.ActualQuantity != null)
                    .Sum(d => (int?)(d.ActualQuantity!.Value - d.SystemQuantity)) ?? 0
            })
            .ToListAsync();

        if (rows.Count == 0)
            return [];

        var ids = rows.Select(r => r.Id).ToArray();
        var approvedAtMap = await db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == "STOCK_TAKE" && h.NewStatus == OrderStatus.Approved && ids.Contains(h.DocumentId))
            .GroupBy(h => h.DocumentId)
            .Select(g => new { DocumentId = g.Key, ApprovedAt = g.Max(h => h.ChangedAt) })
            .ToDictionaryAsync(x => x.DocumentId, x => x.ApprovedAt);

        var missingApprovedIds = rows
            .Where(r => string.Equals(r.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase) && !approvedAtMap.ContainsKey(r.Id))
            .Select(r => (long)r.Id)
            .ToArray();

        if (missingApprovedIds.Length > 0)
        {
            var auditFallback = await db.AuditLogs.AsNoTracking()
                .Where(a => a.Action == "ADJUST" &&
                    (a.Module == "STOCKTAKE" || a.Module == "STOCK_TAKE") &&
                    a.ReferenceId.HasValue &&
                    missingApprovedIds.Contains(a.ReferenceId.Value))
                .GroupBy(a => a.ReferenceId!.Value)
                .Select(g => new { DocumentId = (int)g.Key, ApprovedAt = g.Max(a => a.CreatedAt) })
                .ToListAsync();

            foreach (var item in auditFallback)
                approvedAtMap[item.DocumentId] = item.ApprovedAt;
        }

        return rows.Select(r => new StockTakeListItemViewModel
        {
            Id = r.Id,
            Code = r.Code,
            Status = r.Status,
            CreatedBy = r.CreatedBy,
            CreatedByName = string.IsNullOrWhiteSpace(r.CreatedByName) ? $"#{r.CreatedBy}" : r.CreatedByName,
            CreatedAt = r.CreatedAt,
            ApprovedBy = r.ApprovedBy,
            ApprovedByName = r.ApprovedByName,
            ApprovedAt = approvedAtMap.TryGetValue(r.Id, out var approvedAt) ? approvedAt : null,
            RejectionReason = r.RejectionReason,
            TotalItems = r.TotalItems,
            CountedItems = r.CountedItems,
            DiscrepancyItems = r.DiscrepancyItems,
            NetDifference = r.NetDifference
        }).ToList();
    }

    public Task<List<Category>> GetActiveCategoriesAsync() =>
        db.Categories.AsNoTracking()
            .Where(x => x.Status == "ACTIVE")
            .OrderBy(x => x.Name)
            .ToListAsync();

    public Task<bool> CategoryIsActiveAsync(int categoryId) =>
        db.Categories.AsNoTracking()
            .AnyAsync(x => x.Id == categoryId && x.Status == "ACTIVE");

    public Task<List<StockTakePreviewProductViewModel>> GetPreviewProductsAsync(int? categoryId) =>
        db.Products.AsNoTracking()
            .Where(x => x.Status == "ACTIVE" && (!categoryId.HasValue || x.CategoryId == categoryId.Value))
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Sku)
            .ThenBy(x => x.Id)
            .Select(x => new StockTakePreviewProductViewModel
            {
                ProductId = x.Id,
                Sku = x.Sku,
                ProductName = x.Name,
                CategoryName = x.Category != null ? x.Category.Name : string.Empty,
                SystemQuantity = x.Inventory == null ? 0 : x.Inventory.Quantity
            })
            .ToListAsync();

    public Task<StockTake?> GetByIdWithDetailsAsync(int id) =>
        db.StockTakes.AsNoTracking()
            .Include(x => x.CreatedByNavigation)
            .Include(x => x.ApprovedByNavigation)
            .Include(x => x.StockTakeDetails)
                .ThenInclude(x => x.Product)
                .ThenInclude(x => x.Category)
            .SingleOrDefaultAsync(x => x.Id == id);

    public Task<List<StatusHistory>> GetStatusHistoryAsync(int stockTakeId) =>
        db.StatusHistories.AsNoTracking()
            .Include(h => h.ChangedByNavigation)
            .Where(h => h.DocumentType == "STOCK_TAKE" && h.DocumentId == stockTakeId)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .ToListAsync();

    public async Task<DateTime?> GetApprovedAtAsync(int stockTakeId)
    {
        var fromHistory = await db.StatusHistories.AsNoTracking()
            .Where(h => h.DocumentType == "STOCK_TAKE" && h.DocumentId == stockTakeId && h.NewStatus == OrderStatus.Approved)
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .Select(h => (DateTime?)h.ChangedAt)
            .FirstOrDefaultAsync();

        if (fromHistory.HasValue)
            return fromHistory;

        return await db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "ADJUST" &&
                (a.Module == "STOCKTAKE" || a.Module == "STOCK_TAKE") &&
                a.ReferenceId == stockTakeId)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Select(a => (DateTime?)a.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public Task<List<StockTakeAdjustmentMovementViewModel>> GetAdjustmentMovementsAsync(int stockTakeId) =>
        db.StockMovements.AsNoTracking()
            .Where(m => m.ReferenceType == "STOCK_TAKE" && m.ReferenceId == stockTakeId)
            .OrderBy(m => m.Product.Name)
            .ThenBy(m => m.Id)
            .Select(m => new StockTakeAdjustmentMovementViewModel
            {
                Id = m.Id,
                ProductId = m.ProductId,
                Sku = m.Product.Sku,
                ProductName = m.Product.Name,
                Quantity = m.Quantity,
                QuantityBefore = m.QuantityBefore,
                QuantityAfter = m.QuantityAfter,
                CreatedByName = m.CreatedByNavigation.FullName,
                CreatedAt = m.CreatedAt
            })
            .ToListAsync();

    public async Task<StockTake?> CreateAsync(int? categoryId, int userId, IReadOnlyDictionary<int, int?>? actualQuantities = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var products = await db.Products.AsNoTracking()
            .Where(x => x.Status == "ACTIVE" && (!categoryId.HasValue || x.CategoryId == categoryId.Value))
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Select(x => new { x.Id, Quantity = x.Inventory == null ? 0 : x.Inventory.Quantity })
            .ToListAsync();

        if (products.Count == 0)
            return null;

        var now = AuditLogPolicy.NowGmt7();
        var code = await GenerateUniqueCodeAsync(now);

        var take = new StockTake
        {
            Code = code,
            CreatedBy = userId,
            Status = OrderStatus.Draft,
            CreatedAt = now
        };

        foreach (var product in products)
        {
            int? actual = null;
            if (actualQuantities is not null && actualQuantities.TryGetValue(product.Id, out var entered))
                actual = entered;

            take.StockTakeDetails.Add(new StockTakeDetail
            {
                ProductId = product.Id,
                SystemQuantity = product.Quantity,
                ActualQuantity = actual
            });
        }

        db.StockTakes.Add(take);
        await db.SaveChangesAsync();

        db.StatusHistories.Add(new StatusHistory
        {
            DocumentType = "STOCK_TAKE",
            DocumentId = take.Id,
            OldStatus = null,
            NewStatus = OrderStatus.Draft,
            Reason = null,
            ChangedBy = userId,
            ChangedAt = now
        });

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = "CREATE",
            Module = "STOCKTAKE",
            ReferenceId = take.Id,
            Metadata = JsonSerializer.Serialize(new { code = take.Code }),
            CreatedAt = now
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return take;
    }

    private IQueryable<StockTake> LockedStockTake(int stockTakeId) =>
        db.StockTakes.FromSqlInterpolated($"SELECT * FROM dbo.stock_takes WITH (UPDLOCK, HOLDLOCK) WHERE id = {stockTakeId}");

    public async Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(
        int stockTakeId,
        IReadOnlyDictionary<int, int?> actualQuantities,
        StockTakeActor actor)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var take = await LockedStockTake(stockTakeId)
            .Include(x => x.StockTakeDetails)
            .SingleOrDefaultAsync();

        if (take is null)
            return UpdateStockTakeResult.NotFound;

        if (!actor.CanManage(take.CreatedBy))
            return UpdateStockTakeResult.Forbidden;

        if (!string.Equals(take.Status, OrderStatus.Draft, StringComparison.Ordinal))
            return UpdateStockTakeResult.NotDraft;

        foreach (var line in take.StockTakeDetails)
        {
            if (actualQuantities.TryGetValue(line.ProductId, out var actual))
                line.ActualQuantity = actual;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = actor.UserId,
            Action = "UPDATE",
            Module = "STOCKTAKE",
            ReferenceId = take.Id,
            Metadata = JsonSerializer.Serialize(new { code = take.Code }),
            CreatedAt = AuditLogPolicy.NowGmt7()
        });

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return UpdateStockTakeResult.Updated;
    }

    public async Task<SubmitStockTakeResult> SubmitAsync(int stockTakeId, StockTakeActor actor)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var createdBy = await LockedStockTake(stockTakeId).Select(x => (int?)x.CreatedBy).SingleOrDefaultAsync();
            if (createdBy is null)
                return SubmitStockTakeResult.NotFound;
            if (!actor.CanManage(createdBy.Value))
                return SubmitStockTakeResult.Forbidden;

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_submit_stock_take @id={stockTakeId}, @user_id={actor.UserId}");
            await transaction.CommitAsync();
            return SubmitStockTakeResult.Submitted;
        }
        catch (SqlException ex) when (ex.Number is 50044 or 50041 or 50045 or 50046)
        {
            return ex.Number switch
            {
                50044 => SubmitStockTakeResult.NotFound,
                50041 => SubmitStockTakeResult.NotDraft,
                50045 => SubmitStockTakeResult.Empty,
                _ => SubmitStockTakeResult.IncompleteQuantities
            };
        }
    }

    public async Task<ApproveStockTakeResult> ApproveAsync(int stockTakeId, int userId)
    {
        try
        {
            var hasMissingActual = await db.StockTakeDetails.AsNoTracking()
                .AnyAsync(d => d.StockTakeId == stockTakeId &&
                    d.ActualQuantity == null &&
                    d.StockTake.Status == OrderStatus.Pending);

            if (hasMissingActual)
                return ApproveStockTakeResult.IncompleteQuantities;

            // sp_approve_stock_take enforces sp_assert_approver, locks stock_takes & inventory,
            // applies delta via sp_apply_stock_delta (Inventory + StockMovement STOCKTAKE_ADJUST),
            // updates status to APPROVED with approved_by, and writes StatusHistory + AuditLog (ADJUST/STOCKTAKE) atomically.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_approve_stock_take @id={stockTakeId}, @user_id={userId}");
            return ApproveStockTakeResult.Approved;
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50044 or 50047 or 50032 or 50033)
        {
            return ex.Number switch
            {
                50001 => ApproveStockTakeResult.Forbidden,
                50044 => ApproveStockTakeResult.NotFound,
                50047 => ApproveStockTakeResult.NotPending,
                50032 => ApproveStockTakeResult.InsufficientStock,
                _ => ApproveStockTakeResult.InventoryUnavailable
            };
        }
    }

    public async Task<RejectStockTakeResult> RejectAsync(int stockTakeId, int userId, string reason)
    {
        try
        {
            const string documentType = "STOCK_TAKE";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_reject_order @doc={documentType}, @id={stockTakeId}, @user_id={userId}, @reason={reason}");
            return RejectStockTakeResult.Rejected;
        }
        catch (SqlException ex) when (ex.Number is 50001 or 50048 or 50050 or 50051)
        {
            return ex.Number switch
            {
                50001 => RejectStockTakeResult.Forbidden,
                50048 => RejectStockTakeResult.InvalidReason,
                50050 => RejectStockTakeResult.NotFound,
                _ => RejectStockTakeResult.NotPending
            };
        }
    }

    public async Task<ReopenStockTakeResult> ReopenAsync(int stockTakeId, StockTakeActor actor)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var take = await LockedStockTake(stockTakeId)
                .Select(x => new { x.CreatedBy, x.Status })
                .SingleOrDefaultAsync();

            if (take is null)
                return ReopenStockTakeResult.NotFound;

            if (!actor.CanManage(take.CreatedBy))
                return ReopenStockTakeResult.Forbidden;

            if (!string.Equals(take.Status, OrderStatus.Rejected, StringComparison.Ordinal))
                return ReopenStockTakeResult.NotRejected;

            const string documentType = "STOCK_TAKE";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_reopen_order @doc={documentType}, @id={stockTakeId}, @user_id={actor.UserId}");

            db.AuditLogs.Add(new AuditLog
            {
                UserId = actor.UserId,
                Action = "REOPEN",
                Module = "STOCKTAKE",
                ReferenceId = stockTakeId,
                CreatedAt = AuditLogPolicy.NowGmt7()
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return ReopenStockTakeResult.Reopened;
        }
        catch (SqlException ex) when (ex.Number is 50050 or 50052)
        {
            return ex.Number == 50050 ? ReopenStockTakeResult.NotFound : ReopenStockTakeResult.NotRejected;
        }
    }

    public Task<DeleteStockTakeResult> DeleteDraftAsync(int stockTakeId, int userId) =>
        DeleteDraftAsync(stockTakeId, userId, manageTransaction: true);

    public async Task<DeleteStockTakeResult> DeleteDraftAsync(int stockTakeId, int userId, bool manageTransaction)
    {
        await using var transaction = manageTransaction
            ? await db.Database.BeginTransactionAsync()
            : null;
        try
        {
            var take = await LockedStockTake(stockTakeId)
                .SingleOrDefaultAsync();
            if (take is null)
                return DeleteStockTakeResult.NotFound;

            if (!string.Equals(take.Status, OrderStatus.Draft, StringComparison.OrdinalIgnoreCase))
                return DeleteStockTakeResult.NotDraft;

            if (take.CreatedBy != userId)
            {
                var role = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.Role).SingleOrDefaultAsync();
                if (role is not ("ADMIN" or "MANAGER"))
                    return DeleteStockTakeResult.Forbidden;
            }

            await db.StockTakeDetails.Where(x => x.StockTakeId == stockTakeId).ExecuteDeleteAsync();
            await db.StockTakes.Where(x => x.Id == stockTakeId).ExecuteDeleteAsync();
            db.ChangeTracker.Clear();
            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
                Action = "DELETE_DRAFT",
                Module = "STOCKTAKE",
                ReferenceId = stockTakeId,
                Metadata = JsonSerializer.Serialize(new { code = take.Code }),
                CreatedAt = AuditLogPolicy.NowGmt7()
            });
            await db.SaveChangesAsync();
            if (transaction is not null)
                await transaction.CommitAsync();
            return DeleteStockTakeResult.Deleted;
        }
        catch (SqlException ex) when (ex.Number == 50022)
        {
            return DeleteStockTakeResult.NotDraft;
        }
    }

    private async Task<string> GenerateUniqueCodeAsync(DateTime now)
    {
        var baseCode = $"ST-{now:yyyyMMddHHmmss}";
        if (!await db.StockTakes.AsNoTracking().AnyAsync(x => x.Code == baseCode))
            return baseCode;

        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{baseCode}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(2))}";
            if (!await db.StockTakes.AsNoTracking().AnyAsync(x => x.Code == candidate))
                return candidate;
        }

        return $"ST-{Guid.NewGuid():N}"[..24];
    }
}
