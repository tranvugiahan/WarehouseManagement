using WarehouseManagement.Models;
using WarehouseManagement.Services;

internal sealed class CheckExpiryStore : IExpiryAlertStore
{
    public List<VExpiryAlert> Rows { get; set; } = [];
    public int? LastRequestedThresholdDays { get; private set; }

    public Task<List<VExpiryAlert>> GetAlertsAsync(int warningThresholdDays)
    {
        LastRequestedThresholdDays = warningThresholdDays;
        return Task.FromResult(Rows);
    }
}
