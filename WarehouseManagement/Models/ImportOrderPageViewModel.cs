namespace WarehouseManagement.Models;

public sealed class ImportOrderPageViewModel
{
    public List<VImportOrderTotal> Orders { get; set; } = [];
    public List<ImportOrder> Drafts { get; set; } = [];
    public HashSet<int> DeletableDraftIds { get; set; } = [];
    public List<Supplier> ActiveSuppliers { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public int? FailedOrderId { get; set; }
    public string? DetailsError { get; set; }
    public List<WarehouseManagement.Models.Requests.AddImportDetailRequest> FailedDetails { get; set; } = [];
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }
}
