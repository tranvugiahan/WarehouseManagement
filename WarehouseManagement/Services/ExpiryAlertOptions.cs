namespace WarehouseManagement.Services;

public sealed class ExpiryAlertOptions
{
    public const string SectionName = "ExpiryAlerts";
    public const int DefaultWarningThresholdDays = 30;
    public const int DefaultUrgentThresholdDays = 7;

    public int WarningThresholdDays { get; set; } = DefaultWarningThresholdDays;

    public int UrgentThresholdDays { get; set; } = DefaultUrgentThresholdDays;

    public int GetEffectiveWarningThresholdDays() =>
        WarningThresholdDays < 0 ? DefaultWarningThresholdDays : WarningThresholdDays;

    public int GetEffectiveUrgentThresholdDays()
    {
        var warning = GetEffectiveWarningThresholdDays();
        var urgent = UrgentThresholdDays < 0 ? DefaultUrgentThresholdDays : UrgentThresholdDays;
        return Math.Min(urgent, warning);
    }
}
