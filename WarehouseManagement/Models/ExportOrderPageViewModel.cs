using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class ExportOrderPageViewModel
{
    public List<VExportOrderTotal> Orders { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public Dictionary<int, int> ProductStocks { get; set; } = [];
    public List<string> AvailableDestinations { get; set; } = [];
    public ExportOrderFilterRequest Filter { get; set; } = new();
    public string? FilterError { get; set; }
    public bool IsDamaged { get; set; }
    public int? FailedOrderId { get; set; }
    public string? FailedOrderCode { get; set; }
    public string? DetailsError { get; set; }
    public List<AddExportDetailRequest> FailedDetails { get; set; } = [];
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }

    public int? GetAvailableStock(Product product) =>
        ProductStocks.TryGetValue(product.Id, out var stock) ? stock : product.Inventory?.Quantity;
}
