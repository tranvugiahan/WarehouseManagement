using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

public sealed class AddImportDetailsRequest
{
    [Required, MinLength(1)] public List<AddImportDetailRequest> Details { get; set; } = [];
}

public sealed class AddImportDetailRequest
{
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    [Required, Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)] public decimal? UnitPrice { get; set; }
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

public sealed class AddExportDetailsRequest
{
    [Required, MinLength(1)] public List<AddExportDetailRequest> Details { get; set; } = [];
}

public sealed class AddExportDetailRequest
{
    [Range(1, int.MaxValue)] public int ProductId { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)] public decimal? UnitPrice { get; set; }
}
