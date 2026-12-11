namespace WarehouseManagement.Models;

public sealed class ExportOrderPageViewModel
{
    public List<VExportOrderTotal> Orders { get; set; } = [];
    public List<ExportOrder> Drafts { get; set; } = [];
    public HashSet<int> DeletableDraftIds { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public Dictionary<int, int> ProductStocks { get; set; } = [];
    public bool IsDamaged { get; set; }
    public int? FailedOrderId { get; set; }
    public string? DetailsError { get; set; }
    public List<WarehouseManagement.Models.Requests.AddExportDetailRequest> FailedDetails { get; set; } = [];
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }
}
