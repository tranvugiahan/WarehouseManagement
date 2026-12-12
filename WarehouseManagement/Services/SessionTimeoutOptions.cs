namespace WarehouseManagement.Services;

public sealed class SessionTimeoutOptions
{
    public const string SectionName = "SessionTimeout";
    public int IdleMinutes { get; set; } = 30;
}
