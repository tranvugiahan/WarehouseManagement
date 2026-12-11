namespace WarehouseManagement.Models;

public sealed class OrderStatusHistoryViewModel
{
    public int OrderId { get; set; }
    public string OrderCode { get; set; } = string.Empty;
    public string CurrentStatus { get; set; } = string.Empty;
    public IReadOnlyList<StatusHistory> Items { get; set; } = [];
}
