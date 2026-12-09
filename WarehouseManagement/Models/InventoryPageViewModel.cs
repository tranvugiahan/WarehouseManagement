using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public sealed class InventoryPageViewModel
{
    public string Filter { get; init; } = "all";
    public IReadOnlyList<ExpiryAlertItem> Alerts { get; init; } = [];
}
