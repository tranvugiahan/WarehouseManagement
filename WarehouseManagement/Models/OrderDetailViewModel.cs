namespace WarehouseManagement.Models;

public sealed class OrderDetailLineViewModel
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductSku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string UnitName { get; set; } = string.Empty;
    public bool HasExpiry { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Quantity * UnitPrice;
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

public sealed class OrderDetailViewModel
{
    public bool IsImport { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string OrderType { get; set; } = string.Empty;
    public bool IsDamaged { get; set; }
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? Destination { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public int? ApprovedBy { get; set; }
    public string? ApprovedByName { get; set; }
    public string? Reason { get; set; }
    public string? RejectionReason { get; set; }
    public string? CancelReason { get; set; }
    public bool HasSubmissionHistory { get; set; }
    public bool CanManage { get; set; }
    public bool CanModify { get; set; }
    public bool CanSubmit { get; set; }
    public string? DraftVersion { get; set; }
    public bool CanDelete { get; set; }
    public bool CanReopen { get; set; }
    public bool CanCopy { get; set; }
    public List<OrderDetailLineViewModel> Lines { get; set; } = [];
    public List<StatusHistory> StatusHistory { get; set; } = [];

    public string ControllerName => IsImport ? "ImportOrder" : "ExportOrder";
    public string OrderKind => IsImport ? "import" : (IsDamaged ? "damaged" : "export");
    public int LineCount => Lines.Count;
    public long TotalQuantity => Lines.Sum(l => (long)l.Quantity);
    public decimal TotalAmount => Lines.Sum(l => l.LineTotal);

    public string OrderTypeLabel => OrderType.ToUpperInvariant() switch
    {
        "IMPORT" => "Nhập kho",
        "DELIVERY" => "Xuất giao hàng",
        "DAMAGE" => "Xuất hư hỏng",
        "EXPIRED" => "Xuất hết hạn",
        _ => IsImport ? "Nhập kho" : "Xuất kho"
    };
}
