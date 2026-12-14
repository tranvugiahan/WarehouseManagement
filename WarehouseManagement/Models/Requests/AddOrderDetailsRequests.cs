using Microsoft.AspNetCore.Mvc.ModelBinding;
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
    [BindNever] public decimal? UnitPrice { get; set; }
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
    [BindNever] public decimal? UnitPrice { get; set; }
}
