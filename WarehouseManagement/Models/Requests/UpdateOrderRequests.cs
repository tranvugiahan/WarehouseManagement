using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

public sealed class UpdateImportOrderRequest
{
    [Range(1, int.MaxValue)] public int SupplierId { get; set; }
    [Required] public DateOnly? ImportDate { get; set; }
    public List<UpdateImportOrderDetailRequest> Details { get; set; } = [];
}

public sealed class UpdateImportOrderDetailRequest
{
    [Range(1, int.MaxValue)] public int Id { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)] public decimal UnitPrice { get; set; }
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

public sealed class UpdateExportOrderRequest
{
    [Required] public DateOnly? ExportDate { get; set; }
    [StringLength(255)] public string? Destination { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
    public List<UpdateExportOrderDetailRequest> Details { get; set; } = [];
}

public sealed class UpdateExportOrderDetailRequest
{
    [Range(1, int.MaxValue)] public int Id { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)] public decimal UnitPrice { get; set; }
}
