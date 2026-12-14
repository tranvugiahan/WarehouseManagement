using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class ImportOrderDraftDetailItem
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductSku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public bool HasExpiry { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

public sealed class ImportOrderDraftInfo
{
    public int OrderId { get; set; }
    public int CreatedBy { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public DateOnly ImportDate { get; set; }
    public string? RejectionReason { get; set; }
    public bool CanModify { get; set; }
    public bool CanSubmit { get; set; }
    public bool HasSubmissionHistory { get; set; }
    internal long LastStatusHistoryId { get; set; }
    public string Version => OrderDraftVersion.ForImport(this);
    public bool CanDelete { get; set; }
    public List<ImportOrderDraftDetailItem> Details { get; set; } = [];
}

public sealed class ImportOrderPageViewModel
{
    public List<VImportOrderTotal> Orders { get; set; } = [];
    public Dictionary<int, ImportOrderDraftInfo> DraftOrders { get; set; } = [];
    public List<Supplier> ActiveSuppliers { get; set; } = [];
    public List<Supplier> FilterSuppliers { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public ImportOrderFilterRequest Filter { get; set; } = new();
    public string? FilterError { get; set; }
    public int? FailedOrderId { get; set; }
    public string? DetailsError { get; set; }
    public List<AddImportDetailRequest> FailedDetails { get; set; } = [];
    public CreateImportOrderRequest? FailedCreateOrder { get; set; }
    public string? CreateOrderError { get; set; }
    public OrderStatusHistoryViewModel? StatusHistory { get; set; }

    public ImportOrderDraftInfo? GetDraftInfo(int orderId) =>
        DraftOrders.TryGetValue(orderId, out var info) ? info : null;

    public bool CanDelete(int orderId) =>
        DraftOrders.TryGetValue(orderId, out var info) && info.CanDelete;
}
