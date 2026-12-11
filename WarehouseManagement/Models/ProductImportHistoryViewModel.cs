namespace WarehouseManagement.Models;

public sealed class ProductImportHistoryItem
{
    public int ImportDetailId { get; set; }
    public int ImportOrderId { get; set; }
    public string ImportCode { get; set; } = string.Empty;
    public DateOnly ImportDate { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Quantity * UnitPrice;
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string Status { get; set; } = string.Empty;
    public string CreatedByName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public sealed class ProductImportHistoryViewModel
{
    public List<Product> Products { get; set; } = [];
    public int? SelectedProductId { get; set; }
    public Product? SelectedProduct { get; set; }
    public string StatusFilter { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public List<ProductImportHistoryItem> History { get; set; } = [];

    public int TotalEntries => History.Count;
    public int ApprovedEntries => History.Count(x => x.Status.Equals("APPROVED", StringComparison.OrdinalIgnoreCase));
    public int TotalQuantity => History.Sum(x => x.Quantity);
    public int ApprovedQuantity => History.Where(x => x.Status.Equals("APPROVED", StringComparison.OrdinalIgnoreCase)).Sum(x => x.Quantity);
    public decimal TotalAmount => History.Sum(x => x.LineTotal);
    public decimal ApprovedAmount => History.Where(x => x.Status.Equals("APPROVED", StringComparison.OrdinalIgnoreCase)).Sum(x => x.LineTotal);
}
