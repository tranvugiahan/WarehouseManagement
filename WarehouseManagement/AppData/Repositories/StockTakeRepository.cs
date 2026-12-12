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
    public async Task<List<StockTakeListItemViewModel>> GetListAsync(StockTakeFilterRequest filter)
    {
        var query = db.StockTakes.AsNoTracking();

        if (!string.IsNullOrEmpty(filter.Status))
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

        var rows = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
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

    public async Task<StockTake?> CreateAsync(int? categoryId, int userId)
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
            take.StockTakeDetails.Add(new StockTakeDetail
            {
                ProductId = product.Id,
                SystemQuantity = product.Quantity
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

    public async Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(
        int stockTakeId,
        IReadOnlyDictionary<int, int?> actualQuantities,
        int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var take = await db.StockTakes
            .Include(x => x.StockTakeDetails)
            .SingleOrDefaultAsync(x => x.Id == stockTakeId);

        if (take is null)
            return UpdateStockTakeResult.NotFound;

        if (!string.Equals(take.Status, OrderStatus.Draft, StringComparison.Ordinal))
            return UpdateStockTakeResult.NotDraft;

        foreach (var line in take.StockTakeDetails)
        {
            if (actualQuantities.TryGetValue(line.ProductId, out var actual))
                line.ActualQuantity = actual;
        }

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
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

    public async Task<SubmitStockTakeResult> SubmitAsync(int stockTakeId, int userId)
    {
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_submit_stock_take @id={stockTakeId}, @user_id={userId}");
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

    public async Task<ReopenStockTakeResult> ReopenAsync(int stockTakeId, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var status = await db.StockTakes
                .FromSqlInterpolated($"SELECT * FROM dbo.stock_takes WITH (UPDLOCK, HOLDLOCK) WHERE id = {stockTakeId}")
                .Select(x => x.Status)
                .SingleOrDefaultAsync();

            if (status is null)
                return ReopenStockTakeResult.NotFound;

            if (!string.Equals(status, OrderStatus.Rejected, StringComparison.Ordinal))
                return ReopenStockTakeResult.NotRejected;

            const string documentType = "STOCK_TAKE";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.sp_reopen_order @doc={documentType}, @id={stockTakeId}, @user_id={userId}");

            db.AuditLogs.Add(new AuditLog
            {
                UserId = userId,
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
