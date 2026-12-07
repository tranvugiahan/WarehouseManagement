namespace WarehouseManagement.Models;

public sealed class OrderProductOption
{
    public int Id { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string UnitName { get; set; } = string.Empty;
    public decimal CostPrice { get; set; }
    public decimal ExportPrice { get; set; }
    public bool HasExpiry { get; set; }
    public int AvailableStock { get; set; }
}

public sealed class OrderSupplierOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class ImportOrderDetailView
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string UnitName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public bool HasExpiry { get; set; }
}

public sealed class ImportOrderExtraView
{
    public int Id { get; set; }
    public int CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public string? RejectionReason { get; set; }
    public bool CanDelete { get; set; }
    public List<ImportOrderDetailView> Details { get; set; } = [];
}

public sealed class ImportOrderPageData
{
    public Dictionary<int, ImportOrderExtraView> OrdersById { get; set; } = [];
    public List<OrderSupplierOption> Suppliers { get; set; } = [];
    public List<OrderProductOption> Products { get; set; } = [];
}

public sealed class ExportOrderDetailView
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string UnitName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int AvailableStock { get; set; }
}

public sealed class ExportOrderExtraView
{
    public int Id { get; set; }
    public int CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? RejectionReason { get; set; }
    public bool CanDelete { get; set; }
    public List<ExportOrderDetailView> Details { get; set; } = [];
}

public sealed class ExportOrderPageData
{
    public Dictionary<int, ExportOrderExtraView> OrdersById { get; set; } = [];
    public List<OrderProductOption> Products { get; set; } = [];
}
