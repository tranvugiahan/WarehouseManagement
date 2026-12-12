namespace WarehouseManagement.Services;

public static class OrderStatus
{
    public const string Draft = "DRAFT";
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";

    public static string DisplayName(string? status) => status switch
    {
        Draft => "Nháp",
        Pending => "Chờ duyệt",
        Approved => "Đã duyệt",
        Rejected => "Bị từ chối",
        Cancelled => "Đã hủy",
        _ => status ?? "Không xác định"
    };

    public static bool IsValid(string? status) => status is Draft or Pending or Approved or Rejected or Cancelled;

    public static bool CanTransition(string? current, string? next) => (current, next) switch
    {
        (Draft, Pending) => true,
        (Pending, Approved or Rejected) => true,
        (Rejected, Draft) => true,
        (Approved, Cancelled) => true,
        _ => false
    };

    public static bool IsSubmissionHistoryEntry(string? oldStatus, string? newStatus) =>
        !string.Equals(newStatus, Draft, StringComparison.OrdinalIgnoreCase) ||
        (oldStatus is not null && !string.Equals(oldStatus, Draft, StringComparison.OrdinalIgnoreCase));

    public static bool CanDeleteDraft(string? status, bool hasSubmissionHistory) =>
        string.Equals(status, Draft, StringComparison.OrdinalIgnoreCase) && !hasSubmissionHistory;
}
