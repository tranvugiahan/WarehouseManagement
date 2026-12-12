using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

public sealed class CreateImportOrderRequest
{
    [StringLength(30)]
    public string? Code { get; set; }

    [Range(1, int.MaxValue)]
    public int SupplierId { get; set; }

    [Required]
    public DateOnly? ImportDate { get; set; }

    public List<AddImportDetailRequest>? Details { get; set; }

    public bool SubmitAfterCreate { get; set; }
}

public sealed class CreateExportOrderRequest
{
    [Required]
    public string Type { get; set; } = string.Empty;

    [StringLength(30)]
    public string? Code { get; set; }

    [StringLength(255)]
    public string? Destination { get; set; }

    [StringLength(500)]
    public string? Reason { get; set; }

    [Required]
    public DateOnly? ExportDate { get; set; }

    public List<AddExportDetailRequest>? Details { get; set; }

    public bool SubmitAfterCreate { get; set; }

    public bool AutoGenerateCode { get; set; }
}
