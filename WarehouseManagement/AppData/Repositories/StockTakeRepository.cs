using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class StockTakeRepository(WarehouseDbContext db)
{
    public Task<List<StockTake>> GetAllAsync() =>
        db.StockTakes.AsNoTracking()
            .Include(x => x.CreatedByNavigation)
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync();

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
            .Include(x => x.StockTakeDetails)
                .ThenInclude(x => x.Product)
                .ThenInclude(x => x.Category)
            .SingleOrDefaultAsync(x => x.Id == id);

    public async Task<StockTake?> CreateAsync(int? categoryId, int userId)
    {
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

        return take;
    }

    public async Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(
        int stockTakeId,
        IReadOnlyDictionary<int, int?> actualQuantities,
        int userId)
    {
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
        return UpdateStockTakeResult.Updated;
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
