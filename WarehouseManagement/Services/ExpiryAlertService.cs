using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public enum ExpiryAlertStatus { Expired, Today, Urgent, Soon }

public sealed record ExpiryAlertItem(VExpiryAlert Source, ExpiryAlertStatus Status);
public sealed record ExpiryAlertSummary(List<ExpiryAlertItem> Alerts, int ExpiredProductCount, int ExpiringProductCount);

public interface IExpiryAlertStore
{
    Task<List<VExpiryAlert>> GetAlertsAsync();
}

public sealed class ExpiryAlertService(IExpiryAlertStore store)
{
    public async Task<InventoryPageViewModel> GetPageAsync(string? filter)
    {
        var normalized = filter is "expired" or "urgent" or "soon" ? filter : "all";
        var summary = await GetSummaryAsync();
        var alerts = summary.Alerts.Where(item => normalized switch
        {
            "expired" => item.Status == ExpiryAlertStatus.Expired,
            "urgent" => item.Status is ExpiryAlertStatus.Today or ExpiryAlertStatus.Urgent,
            "soon" => item.Status == ExpiryAlertStatus.Soon,
            _ => true
        }).ToList();
        return new InventoryPageViewModel { Filter = normalized, Alerts = alerts };
    }

    public async Task<ExpiryAlertSummary> GetSummaryAsync()
    {
        var rows = await store.GetAlertsAsync();
        var alerts = rows.Where(row => row.DaysToExpiry is <= 30)
            .OrderBy(row => row.DaysToExpiry).ThenBy(row => row.ProductId).ThenBy(row => row.ImportDetailId)
            .Select(row => new ExpiryAlertItem(row, row.DaysToExpiry switch
            {
                < 0 => ExpiryAlertStatus.Expired,
                0 => ExpiryAlertStatus.Today,
                <= 7 => ExpiryAlertStatus.Urgent,
                _ => ExpiryAlertStatus.Soon
            })).ToList();

        return new ExpiryAlertSummary(alerts,
            alerts.Where(item => item.Status == ExpiryAlertStatus.Expired).Select(item => item.Source.ProductId).Distinct().Count(),
            alerts.Where(item => item.Status != ExpiryAlertStatus.Expired).Select(item => item.Source.ProductId).Distinct().Count());
    }
}
