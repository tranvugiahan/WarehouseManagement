namespace WarehouseManagement.Models;

public enum ExportFileFormat
{
    Excel,
    Pdf
}

public enum ExportOperationStatus
{
    Succeeded,
    Forbidden,
    InvalidInput,
    NotFound
}

public enum ExportColumnAlignment
{
    Left,
    Center,
    Right
}

public enum ExportCellKind
{
    Text,
    Integer,
    SignedInteger,
    Currency,
    Date,
    DateTime
}

public sealed record ExportColumn(
    string Header,
    ExportColumnAlignment Alignment = ExportColumnAlignment.Left,
    ExportCellKind Kind = ExportCellKind.Text,
    float RelativeWidth = 1f);

public sealed record ExportCellValue(
    string DisplayText,
    decimal? NumericValue = null,
    ExportCellKind Kind = ExportCellKind.Text)
{
    public static ExportCellValue Text(string? value) =>
        new(string.IsNullOrWhiteSpace(value) ? "—" : value.Trim(), null, ExportCellKind.Text);

    public static ExportCellValue Blank() =>
        new(string.Empty, null, ExportCellKind.Text);

    public static ExportCellValue Integer(long value) =>
        new(value.ToString("N0"), value, ExportCellKind.Integer);

    public static ExportCellValue SignedInteger(long value) =>
        new(value >= 0 ? $"+{value:N0}" : value.ToString("N0"), value, ExportCellKind.SignedInteger);

    public static ExportCellValue Currency(decimal value) =>
        new($"{value:N0} ₫", value, ExportCellKind.Currency);

    public static ExportCellValue Date(DateOnly value) =>
        new(value.ToString("dd/MM/yyyy"), null, ExportCellKind.Date);

    public static ExportCellValue DateTimeText(string formattedGmt7) =>
        new(formattedGmt7, null, ExportCellKind.DateTime);
}

public sealed record ExportMetadataItem(string Label, string Value);

public sealed record ExportSummaryItem(string Label, string Value);

public sealed record ExportSheetSpec(
    string SheetName,
    string Title,
    IReadOnlyList<ExportColumn> Columns,
    IReadOnlyList<IReadOnlyList<ExportCellValue>> Rows,
    IReadOnlyList<ExportCellValue>? TotalRow = null,
    string EmptyMessage = "Không có dữ liệu phù hợp với điều kiện đã chọn.");

public sealed record ExportDocumentSpec(
    string FileBaseName,
    string Title,
    string Subtitle,
    DateTime GeneratedAtGmt7,
    string GeneratedBy,
    IReadOnlyList<ExportMetadataItem> Filters,
    IReadOnlyList<ExportSummaryItem> Summary,
    IReadOnlyList<ExportSheetSpec> Sheets,
    bool Landscape = true);

public sealed record ExportFilePayload(
    byte[] Content,
    string ContentType,
    string FileName,
    ExportFileFormat Format,
    int RowCount,
    bool IsTruncated = false,
    int? TotalMatchingCount = null);

public sealed record ExportOperationResult(
    ExportOperationStatus Status,
    ExportFilePayload? File = null,
    string? ErrorMessage = null)
{
    public static ExportOperationResult Success(ExportFilePayload file) =>
        new(ExportOperationStatus.Succeeded, file, null);

    public static ExportOperationResult Forbidden() =>
        new(ExportOperationStatus.Forbidden, null, "Bạn không có quyền xuất tệp báo cáo.");

    public static ExportOperationResult Invalid(string message) =>
        new(ExportOperationStatus.InvalidInput, null, message);

    public static ExportOperationResult NotFound(string message) =>
        new(ExportOperationStatus.NotFound, null, message);
}
