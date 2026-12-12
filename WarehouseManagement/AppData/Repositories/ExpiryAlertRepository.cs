using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class ExpiryAlertRepository : IExpiryAlertStore
{
    private readonly WarehouseDbContext _context;
    private readonly Func<DateOnly>? _todayProvider;

    [ActivatorUtilitiesConstructor]
    public ExpiryAlertRepository(WarehouseDbContext context)
    {
        _context = context;
        _todayProvider = null;
    }

    public ExpiryAlertRepository(WarehouseDbContext context, Func<DateOnly> todayProvider)
    {
        _context = context;
        _todayProvider = todayProvider;
    }

    public IQueryable<VExpiryAlert> BuildRelationalQuery(int warningThresholdDays)
    {
        var effectiveThreshold = warningThresholdDays < 0
            ? ExpiryAlertOptions.DefaultWarningThresholdDays
            : warningThresholdDays;

        return _context.VExpiryAlerts.AsNoTracking()
            .Where(alert => alert.ExpiryDate != null
                         && alert.DaysToExpiry != null
                         && alert.DaysToExpiry <= effectiveThreshold
                         && alert.CurrentStock > 0)
            .OrderBy(alert => alert.DaysToExpiry)
            .ThenBy(alert => alert.ProductId)
            .ThenBy(alert => alert.ImportDetailId);
    }

    public Task<List<VExpiryAlert>> GetAlertsAsync(int warningThresholdDays)
    {
        var effectiveThreshold = warningThresholdDays < 0
            ? ExpiryAlertOptions.DefaultWarningThresholdDays
            : warningThresholdDays;

        if (_context.Database.IsRelational())
            return BuildRelationalQuery(effectiveThreshold).ToListAsync();

        return GetInMemoryAlertsAsync(effectiveThreshold);
    }

    private async Task<List<VExpiryAlert>> GetInMemoryAlertsAsync(int warningThresholdDays)
    {
        var today = _todayProvider?.Invoke() ?? GetVietnamToday();

        var candidates = await (
            from detail in _context.ImportOrderDetails.AsNoTracking()
            join order in _context.ImportOrders.AsNoTracking() on detail.ImportOrderId equals order.Id
            join product in _context.Products.AsNoTracking() on detail.ProductId equals product.Id
            join inventory in _context.Inventories.AsNoTracking() on product.Id equals inventory.ProductId
            where order.Status == OrderStatus.Approved
               && product.HasExpiry
               && detail.ExpiryDate != null
               && inventory.Quantity > 0
            select new VExpiryAlert
            {
                ProductId = product.Id,
                Sku = product.Sku,
                ProductName = product.Name,
                ImportOrderId = order.Id,
                ImportCode = order.Code,
                ImportDate = order.ImportDate,
                ImportDetailId = detail.Id,
                ImportedQuantity = detail.Quantity,
                ManufacturingDate = detail.ManufacturingDate,
                ExpiryDate = detail.ExpiryDate,
                CurrentStock = inventory.Quantity
            }).ToListAsync();

        foreach (var row in candidates)
            row.DaysToExpiry = row.ExpiryDate!.Value.DayNumber - today.DayNumber;

        return candidates
            .Where(row => row.DaysToExpiry <= warningThresholdDays)
            .OrderBy(row => row.DaysToExpiry)
            .ThenBy(row => row.ProductId)
            .ThenBy(row => row.ImportDetailId)
            .ToList();
    }

    private static DateOnly GetVietnamToday()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        }
    }
}
