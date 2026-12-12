using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public enum ExpiryAlertLevel { ExpiringSoon, Expired }

public enum ExpiryAlertStatus { Expired, Today, Urgent, Soon }

public sealed record ExpiryAlertItem(VExpiryAlert Source, ExpiryAlertStatus Status)
{
    public ExpiryAlertLevel Level =>
        Status == ExpiryAlertStatus.Expired ? ExpiryAlertLevel.Expired : ExpiryAlertLevel.ExpiringSoon;

    public bool IsExpired => Level == ExpiryAlertLevel.Expired;
}

public sealed record ExpiryAlertSummary(
    List<ExpiryAlertItem> Alerts,
    int ExpiredProductCount,
    int ExpiringProductCount,
    int WarningThresholdDays = ExpiryAlertOptions.DefaultWarningThresholdDays,
    int UrgentThresholdDays = ExpiryAlertOptions.DefaultUrgentThresholdDays)
{
    public List<ExpiryAlertItem> ExpiredAlerts =>
        Alerts.Where(item => item.IsExpired).ToList();

    public List<ExpiryAlertItem> ExpiringSoonAlerts =>
        Alerts.Where(item => !item.IsExpired).ToList();

    public int ExpiredAlertCount => Alerts.Count(item => item.IsExpired);

    public int ExpiringAlertCount => Alerts.Count(item => !item.IsExpired);
}

public interface IExpiryAlertStore
{
    Task<List<VExpiryAlert>> GetAlertsAsync(int warningThresholdDays);
}

public sealed class ExpiryAlertService
{
    private readonly IExpiryAlertStore _store;
    private readonly Func<ExpiryAlertOptions> _getOptions;

    [ActivatorUtilitiesConstructor]
    public ExpiryAlertService(IExpiryAlertStore store, IOptionsMonitor<ExpiryAlertOptions> options)
        : this(store, () => options.CurrentValue)
    {
    }

    public ExpiryAlertService(IExpiryAlertStore store)
        : this(store, () => new ExpiryAlertOptions())
    {
    }

    public ExpiryAlertService(IExpiryAlertStore store, ExpiryAlertOptions options)
        : this(store, () => options)
    {
    }

    private ExpiryAlertService(IExpiryAlertStore store, Func<ExpiryAlertOptions> getOptions)
    {
        _store = store;
        _getOptions = getOptions;
    }

    public async Task<InventoryPageViewModel> GetPageAsync(string? filter)
    {
        var normalized = filter is "expired" or "expiring" or "urgent" or "soon" ? filter : "all";
        var summary = await GetSummaryAsync();
        var alerts = summary.Alerts.Where(item => normalized switch
        {
            "expired" => item.IsExpired,
            "expiring" => !item.IsExpired,
            "urgent" => item.Status is ExpiryAlertStatus.Today or ExpiryAlertStatus.Urgent,
            "soon" => item.Status == ExpiryAlertStatus.Soon,
            _ => true
        }).ToList();

        return new InventoryPageViewModel
        {
            Filter = normalized,
            WarningThresholdDays = summary.WarningThresholdDays,
            UrgentThresholdDays = summary.UrgentThresholdDays,
            ExpiredProductCount = summary.ExpiredProductCount,
            ExpiringProductCount = summary.ExpiringProductCount,
            ExpiredAlertCount = summary.ExpiredAlertCount,
            ExpiringAlertCount = summary.ExpiringAlertCount,
            Alerts = alerts
        };
    }

    public async Task<ExpiryAlertSummary> GetSummaryAsync()
    {
        var options = _getOptions() ?? new ExpiryAlertOptions();
        var warningThresholdDays = options.GetEffectiveWarningThresholdDays();
        var urgentThresholdDays = options.GetEffectiveUrgentThresholdDays();

        var rows = await _store.GetAlertsAsync(warningThresholdDays);
        var alerts = rows
            .Where(row => row.CurrentStock > 0
                       && row.DaysToExpiry is not null
                       && row.DaysToExpiry.Value <= warningThresholdDays)
            .OrderBy(row => row.DaysToExpiry)
            .ThenBy(row => row.ProductId)
            .ThenBy(row => row.ImportDetailId)
            .Select(row => new ExpiryAlertItem(row, ClassifyStatus(row.DaysToExpiry!.Value, urgentThresholdDays)))
            .ToList();

        return new ExpiryAlertSummary(
            alerts,
            alerts.Where(item => item.IsExpired).Select(item => item.Source.ProductId).Distinct().Count(),
            alerts.Where(item => !item.IsExpired).Select(item => item.Source.ProductId).Distinct().Count(),
            warningThresholdDays,
            urgentThresholdDays);
    }

    private static ExpiryAlertStatus ClassifyStatus(int daysToExpiry, int urgentThresholdDays)
    {
        if (daysToExpiry < 0) return ExpiryAlertStatus.Expired;
        if (daysToExpiry == 0) return ExpiryAlertStatus.Today;
        if (daysToExpiry <= urgentThresholdDays) return ExpiryAlertStatus.Urgent;
        return ExpiryAlertStatus.Soon;
    }
}
