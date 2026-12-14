using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class ExportOrderDraftDetailItem
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductSku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int? AvailableStock { get; set; }
}

public sealed class ExportOrderDraftInfo
{
    public int OrderId { get; set; }
    public int CreatedBy { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateOnly ExportDate { get; set; }
    public string? Destination { get; set; }
    public string? Reason { get; set; }
    public string? RejectionReason { get; set; }
    public bool CanModify { get; set; }
    public bool CanSubmit { get; set; }
    public bool HasSubmissionHistory { get; set; }
    internal long LastStatusHistoryId { get; set; }
    public string Version => OrderDraftVersion.ForExport(this);
    public bool CanDelete { get; set; }
    public List<ExportOrderDraftDetailItem> Details { get; set; } = [];
}

public sealed class ExportOrderPageViewModel
{
    public List<VExportOrderTotal> Orders { get; set; } = [];
    public Dictionary<int, ExportOrderDraftInfo> DraftOrders { get; set; } = [];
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
    public CreateExportOrderRequest? FailedCreateOrder { get; set; }
    public string? CreateOrderError { get; set; }
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }

    public int? GetAvailableStock(Product product) =>
        ProductStocks.TryGetValue(product.Id, out var stock) ? stock : product.Inventory?.Quantity;

    public ExportOrderDraftInfo? GetDraftInfo(int orderId) =>
        DraftOrders.TryGetValue(orderId, out var info) ? info : null;

    public bool CanDelete(int orderId) =>
        DraftOrders.TryGetValue(orderId, out var info) && info.CanDelete;
}
