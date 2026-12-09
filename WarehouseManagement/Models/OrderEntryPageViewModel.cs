using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models;

public sealed class OrderEntryRequest
{
    [StringLength(30)] public string? Code { get; set; }
    public DateOnly? ExportDate { get; set; }
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    public int SupplierId { get; set; }
    [Range(typeof(decimal), "0", "9999999999999.99")] public decimal? UnitPrice { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    [StringLength(255)] public string? Destination { get; set; }
}

public sealed class OrderEntryPageViewModel
{
    public OrderEntryRequest Entry { get; set; } = new();
    public List<Product> Products { get; set; } = [];
    public List<Supplier> Suppliers { get; set; } = [];
    public List<VImportOrderTotal> Imports { get; set; } = [];
    public List<VExportOrderTotal> Exports { get; set; } = [];
    public bool OpenEntry { get; set; }
}
