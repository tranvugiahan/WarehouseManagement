using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class ImportOrderPageViewModel
{
    public List<VImportOrderTotal> Orders { get; set; } = [];
    public List<Supplier> ActiveSuppliers { get; set; } = [];
    public List<Supplier> FilterSuppliers { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public ImportOrderFilterRequest Filter { get; set; } = new();
    public string? FilterError { get; set; }
    public int? FailedOrderId { get; set; }
    public string? DetailsError { get; set; }
    public List<AddImportDetailRequest> FailedDetails { get; set; } = [];
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }
}
