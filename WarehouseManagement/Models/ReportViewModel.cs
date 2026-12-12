namespace WarehouseManagement.Models;

public enum ReportKind { Movement, Delivery, DamageExpired }

public sealed class ReportViewModel
{
    public ReportKind Kind { get; set; } = ReportKind.Movement;
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Error { get; set; }
    public List<ReportMovementRow> Movement { get; set; } = [];
    public List<VExportByDestination> Deliveries { get; set; } = [];
    public List<VDamageExpiredReport> DamageExpired { get; set; } = [];
}

public sealed record ReportMovementRow(DateOnly Date, string Direction, string Reference, string Counterparty, int Quantity, decimal Amount);
