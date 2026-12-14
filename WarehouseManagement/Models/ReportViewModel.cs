namespace WarehouseManagement.Models;

public enum ReportKind { Movement, Delivery, DamageExpired }

public sealed class ReportViewModel
{
    public ReportKind Kind { get; set; } = ReportKind.Movement;
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public DateOnly TodayGmt7 { get; set; }
    public string? Error { get; set; }
    public List<ReportMovementRow> Movement { get; set; } = [];
    public List<VExportByDestination> Deliveries { get; set; } = [];
    public List<VDamageExpiredReport> DamageExpired { get; set; } = [];
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalCount { get; set; }
    public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public long TotalImportQuantity { get; set; }
    public decimal TotalImportAmount { get; set; }
    public long TotalExportQuantity { get; set; }
    public decimal TotalExportAmount { get; set; }

    public long TotalDeliveryExportQuantity { get; set; }
    public decimal TotalDeliveryExportAmount { get; set; }
    public long TotalDamageExportQuantity { get; set; }
    public decimal TotalDamageExportAmount { get; set; }
    public long TotalExpiredExportQuantity { get; set; }
    public decimal TotalExpiredExportAmount { get; set; }

    public long TotalDeliveryQuantity { get; set; }
    public decimal TotalDeliveryAmount { get; set; }

    public long TotalDamageExpiredQuantity { get; set; }
    public decimal TotalDamageExpiredAmount { get; set; }
}

public sealed record ReportMovementRow(
    DateOnly Date,
    string Direction,
    string Type,
    string Reference,
    string Counterparty,
    int Quantity,
    decimal Amount);
