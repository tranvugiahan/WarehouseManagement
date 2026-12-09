using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class ExpiryAlertRepository(WarehouseDbContext context) : IExpiryAlertStore
{
    public Task<List<VExpiryAlert>> GetAlertsAsync() => context.VExpiryAlerts.AsNoTracking()
        .Where(alert => alert.DaysToExpiry <= 30)
        .OrderBy(alert => alert.DaysToExpiry).ThenBy(alert => alert.ProductId).ThenBy(alert => alert.ImportDetailId)
        .ToListAsync();
}
