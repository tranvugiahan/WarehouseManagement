namespace WarehouseManagement.Services;

public static class OrderStatus
{
    public const string Draft = "DRAFT";
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";

    public static bool IsValid(string? status) => status is Draft or Pending or Approved or Rejected or Cancelled;

    public static bool CanTransition(string? current, string? next) => (current, next) switch
    {
        (Draft, Pending) => true,
        (Pending, Approved or Rejected) => true,
        (Rejected, Draft) => true,
        (Approved, Cancelled) => true,
        _ => false
    };
}
