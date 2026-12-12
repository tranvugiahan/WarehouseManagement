namespace WarehouseManagement.Models;

public sealed record FailedOrderActionState(
    string Action,
    int OrderId,
    string OrderCode,
    string Reason,
    string Error);

public sealed class OrderActionModalsViewModel
{
    public string ControllerName { get; init; } = string.Empty;
    public string OrderTypeLabel { get; init; } = string.Empty;
    public string CancelWarning { get; init; } = string.Empty;
    public FailedOrderActionState? FailedAction { get; init; }
}
