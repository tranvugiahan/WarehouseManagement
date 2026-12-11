namespace WarehouseManagement.Models.Requests;

public sealed class ImportOrderFilterRequest
{
    public string? Status { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public int? SupplierId { get; set; }
    public string? Keyword { get; set; }

    // Accepted for binding tolerance; ignored for import orders so inapplicable filters never drop valid rows.
    public string? Type { get; set; }
    public string? Destination { get; set; }

    public bool HasActiveFilters =>
        !string.IsNullOrEmpty(Status) ||
        FromDate.HasValue ||
        ToDate.HasValue ||
        (SupplierId.HasValue && SupplierId.Value > 0) ||
        !string.IsNullOrEmpty(Keyword);
}

public sealed class ExportOrderFilterRequest
{
    public string? Type { get; set; }
    public string? Status { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Destination { get; set; }
    public string? Keyword { get; set; }

    // Accepted for binding tolerance; ignored for export orders so inapplicable filters never drop valid rows.
    public int? SupplierId { get; set; }

    public bool HasActiveFilters =>
        !string.IsNullOrEmpty(Type) ||
        !string.IsNullOrEmpty(Status) ||
        FromDate.HasValue ||
        ToDate.HasValue ||
        !string.IsNullOrEmpty(Destination) ||
        !string.IsNullOrEmpty(Keyword);
}
