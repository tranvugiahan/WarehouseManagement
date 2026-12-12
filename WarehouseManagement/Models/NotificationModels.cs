namespace WarehouseManagement.Models;

public static class NotificationSeverity
{
    public const string Critical = "critical";
    public const string Warning = "warning";
    public const string Info = "info";

    public static int Priority(string? severity) =>
        severity?.Trim().ToLowerInvariant() switch
        {
            Critical => 0,
            Warning => 1,
            _ => 2
        };
}

public sealed record NotificationItemDto(
    string Key,
    string Severity,
    string Title,
    string Description,
    int Count,
    string Url,
    string Icon);

public sealed record NotificationSummaryResponse(
    int TotalCount,
    int CriticalCount,
    string Signature,
    DateTime GeneratedAtGmt7,
    IReadOnlyList<NotificationItemDto> Items);

public sealed record NotificationDocumentCounts(
    int ImportCount,
    int DeliveryExportCount,
    int DamagedExportCount,
    int StockTakeCount);

public sealed record NotificationChangeEvent(
    long Version,
    string Reason,
    DateTime OccurredAtGmt7);
