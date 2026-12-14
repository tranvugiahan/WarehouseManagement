using System.Security.Claims;
using System.Text;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public sealed class ExportService(
    ReportService reports,
    InventoryService inventory,
    OrderService orders,
    AuditLogService auditLogs,
    ProductService products,
    SupplierService suppliers,
    ExportFileBuilder builder)
{
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string PdfContentType = "application/pdf";

    public const string InvalidFormatMessage =
        "Định dạng xuất tệp không hợp lệ. Vui lòng chọn Excel (.xlsx) hoặc PDF (.pdf).";

    public const string InvalidProductMessage =
        "Vui lòng chọn sản phẩm hợp lệ trước khi xuất tệp.";

    public const string ProductNotFoundMessage =
        "Không tìm thấy sản phẩm cần xuất dữ liệu.";

    public static bool CanExportReports(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true &&
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) &&
        userId > 0 &&
        (user.IsInRole("ADMIN") || user.IsInRole("MANAGER"));

    public static bool CanExportAuditLogs(ClaimsPrincipal? user) =>
        AuditLogService.IsAuthorizedAdmin(user);

    public static bool TryParseFormat(string? rawFormat, out ExportFileFormat format)
    {
        var normalized = rawFormat?.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "xlsx":
            case "excel":
                format = ExportFileFormat.Excel;
                return true;
            case "pdf":
                format = ExportFileFormat.Pdf;
                return true;
            default:
                format = default;
                return false;
        }
    }

    public async Task<ExportOperationResult> ExportReportAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        ReportKind kind,
        DateOnly? fromDate,
        DateOnly? toDate,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        var report = await reports.GetAsync(kind, fromDate, toDate, hasInvalidFilterInput, utcNow);
        if (!string.IsNullOrWhiteSpace(report.Error))
            return ExportOperationResult.Invalid(report.Error);

        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);
        var dateRangeText = FormatDateRange(report.FromDate, report.ToDate);

        ExportDocumentSpec spec = report.Kind switch
        {
            ReportKind.Movement => BuildMovementReportSpec(report, dateRangeText, generatedAtGmt7, generatedBy),
            ReportKind.Delivery => BuildDeliveryReportSpec(report, dateRangeText, generatedAtGmt7, generatedBy),
            _ => BuildDamageExpiredReportSpec(report, dateRangeText, generatedAtGmt7, generatedBy)
        };

        var rowCount = report.Kind switch
        {
            ReportKind.Movement => report.Movement.Count,
            ReportKind.Delivery => report.Deliveries.Count,
            _ => report.DamageExpired.Count
        };

        return BuildResult(spec, format, rowCount);
    }

    public async Task<ExportOperationResult> ExportInventoryAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        InventoryFilterRequest? filter,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        if (hasInvalidFilterInput)
            return ExportOperationResult.Invalid(InventoryService.InvalidFilterMessage);

        var snapshot = await inventory.GetInventoryAsync(filter);
        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);

        var filters = new List<ExportMetadataItem>();
        if (snapshot.Filter.CategoryId.HasValue)
        {
            var catName = snapshot.Items.FirstOrDefault()?.CategoryName ?? $"#{snapshot.Filter.CategoryId.Value}";
            filters.Add(new("Nhóm hàng", catName));
        }
        if (snapshot.Filter.ProductId.HasValue)
        {
            var prodLabel = snapshot.Items.FirstOrDefault() is { } item
                ? $"{item.Sku} - {item.ProductName}"
                : $"#{snapshot.Filter.ProductId.Value}";
            filters.Add(new("Sản phẩm", prodLabel));
        }
        if (!string.IsNullOrWhiteSpace(snapshot.Filter.Keyword))
            filters.Add(new("Từ khóa", snapshot.Filter.Keyword));
        if (filters.Count == 0)
            filters.Add(new("Phạm vi", "Tất cả sản phẩm tồn kho"));

        var totalQuantity = snapshot.Items.Sum(i => (long)i.Quantity);
        var totalStockValue = snapshot.Items.Sum(i => i.StockValue ?? i.Quantity * i.CostPrice);

        var summary = new List<ExportSummaryItem>
        {
            new("Số sản phẩm", snapshot.Items.Count.ToString("N0")),
            new("Tổng số lượng tồn", totalQuantity.ToString("N0")),
            new("Tổng giá trị tồn", $"{totalStockValue:N0} ₫")
        };

        var itemColumns = new List<ExportColumn>
        {
            new("Mã SKU", ExportColumnAlignment.Left, ExportCellKind.Text, 1.0f),
            new("Sản phẩm", ExportColumnAlignment.Left, ExportCellKind.Text, 2.0f),
            new("Nhóm hàng", ExportColumnAlignment.Left, ExportCellKind.Text, 1.3f),
            new("ĐVT", ExportColumnAlignment.Center, ExportCellKind.Text, 0.7f),
            new("Tồn hiện tại", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.9f),
            new("Định mức", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.8f),
            new("Đơn giá vốn", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.1f),
            new("Giá trị tồn", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.2f),
            new("Trạng thái SP", ExportColumnAlignment.Center, ExportCellKind.Text, 1.0f),
            new("Cập nhật (GMT+7)", ExportColumnAlignment.Center, ExportCellKind.DateTime, 1.3f)
        };

        var itemRows = snapshot.Items.Select(item =>
        {
            var stockValue = item.StockValue ?? item.Quantity * item.CostPrice;
            var statusLabel = string.Equals(item.ProductStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase)
                ? "Đang bán"
                : "Ngừng bán";
            return (IReadOnlyList<ExportCellValue>)
            [
                ExportCellValue.Text(item.Sku),
                ExportCellValue.Text(item.ProductName),
                ExportCellValue.Text(item.CategoryName),
                ExportCellValue.Text(item.UnitName),
                ExportCellValue.Integer(item.Quantity),
                ExportCellValue.Integer(item.MinimumStock),
                ExportCellValue.Currency(item.CostPrice),
                ExportCellValue.Currency(stockValue),
                ExportCellValue.Text(statusLabel),
                ExportCellValue.DateTimeText(InventoryService.FormatGmt7Timestamp(item.UpdatedAt))
            ];
        }).ToList();

        IReadOnlyList<ExportCellValue> itemTotalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{snapshot.Items.Count:N0} sản phẩm"),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(totalQuantity),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Currency(totalStockValue),
            ExportCellValue.Blank(),
            ExportCellValue.Blank()
        ];

        var categoryColumns = new List<ExportColumn>
        {
            new("Nhóm hàng", ExportColumnAlignment.Left, ExportCellKind.Text, 2.2f),
            new("Số sản phẩm", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.0f),
            new("Tổng số lượng tồn", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.2f),
            new("Tổng giá trị tồn", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.4f)
        };

        var categoryRows = snapshot.CategorySummaries.Select(cat => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Text(cat.CategoryName),
            ExportCellValue.Integer(cat.ProductCount),
            ExportCellValue.Integer(cat.TotalQuantity),
            ExportCellValue.Currency(cat.TotalStockValue)
        ]).ToList();

        IReadOnlyList<ExportCellValue> categoryTotalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Integer(snapshot.CategorySummaries.Sum(c => c.ProductCount)),
            ExportCellValue.Integer(snapshot.CategorySummaries.Sum(c => c.TotalQuantity)),
            ExportCellValue.Currency(snapshot.CategorySummaries.Sum(c => c.TotalStockValue))
        ];

        var spec = new ExportDocumentSpec(
            FileBaseName: "ton-kho-hien-tai",
            Title: "Báo cáo tra cứu tồn kho hiện tại",
            Subtitle: "Số liệu tồn kho theo sản phẩm và tổng hợp theo nhóm hàng (GMT+7)",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters: filters,
            Summary: summary,
            Sheets:
            [
                new ExportSheetSpec(
                    "TonKho",
                    "Chi tiết tồn kho hiện tại",
                    itemColumns,
                    itemRows,
                    itemTotalRow,
                    "Không có sản phẩm tồn kho phù hợp với bộ lọc."),
                new ExportSheetSpec(
                    "TongHopNhomHang",
                    "Tổng hợp tồn theo nhóm hàng",
                    categoryColumns,
                    categoryRows,
                    categoryTotalRow,
                    "Không có dữ liệu tổng hợp theo nhóm hàng.")
            ],
            Landscape: true);

        return BuildResult(spec, format, snapshot.Items.Count);
    }

    public async Task<ExportOperationResult> ExportStockMovementsAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        int? productId,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        if (hasInvalidFilterInput || productId is null or <= 0)
            return ExportOperationResult.Invalid(InvalidProductMessage);

        var stock = await inventory.GetProductStockAsync(productId.Value);
        var product = await products.GetByIdAsync(productId.Value);
        if (stock is null && product is null)
            return ExportOperationResult.NotFound(ProductNotFoundMessage);

        var sku = stock?.Sku ?? product?.Sku ?? $"SP-{productId.Value}";
        var productName = stock?.ProductName ?? product?.Name ?? $"Sản phẩm #{productId.Value}";
        var currentQty = stock?.Quantity ?? 0;

        var movements = await inventory.GetStockMovementsAsync(productId.Value);
        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);

        var totalIncrease = movements.Where(m => m.Quantity > 0).Sum(m => (long)m.Quantity);
        var totalDecrease = movements.Where(m => m.Quantity < 0).Sum(m => (long)Math.Abs(m.Quantity));

        var columns = new List<ExportColumn>
        {
            new("Thời điểm (GMT+7)", ExportColumnAlignment.Center, ExportCellKind.DateTime, 1.4f),
            new("Nghiệp vụ", ExportColumnAlignment.Left, ExportCellKind.Text, 1.4f),
            new("Chứng từ tham chiếu", ExportColumnAlignment.Left, ExportCellKind.Text, 1.5f),
            new("Thay đổi", ExportColumnAlignment.Right, ExportCellKind.SignedInteger, 0.9f),
            new("Tồn trước", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.9f),
            new("Tồn sau", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.9f),
            new("Người thực hiện", ExportColumnAlignment.Left, ExportCellKind.Text, 1.3f)
        };

        var rows = movements.Select(m => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.DateTimeText(InventoryService.FormatGmt7Timestamp(m.CreatedAt)),
            ExportCellValue.Text($"{InventoryService.MovementTypeDisplayName(m.Type)} ({m.Type})"),
            ExportCellValue.Text($"{InventoryService.ReferenceTypeDisplayName(m.ReferenceType)} ({m.ReferenceType} #{m.ReferenceId})"),
            ExportCellValue.SignedInteger(m.Quantity),
            ExportCellValue.Integer(m.QuantityBefore),
            ExportCellValue.Integer(m.QuantityAfter),
            ExportCellValue.Text(m.CreatedByName)
        ]).ToList();

        var netChange = movements.Sum(m => (long)m.Quantity);
        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{movements.Count:N0} lượt biến động"),
            ExportCellValue.Blank(),
            ExportCellValue.SignedInteger(netChange),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(currentQty),
            ExportCellValue.Blank()
        ];

        var spec = new ExportDocumentSpec(
            FileBaseName: $"bien-dong-ton-{SanitizeFileSlug(sku)}",
            Title: $"Lịch sử biến động tồn kho — {sku}",
            Subtitle: $"Thẻ kho của {productName} · Lịch sử chỉ xem · GMT+7",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters:
            [
                new("Sản phẩm", $"{sku} - {productName}"),
                new("Tồn hiện tại", currentQty.ToString("N0"))
            ],
            Summary:
            [
                new("Số lượt biến động", movements.Count.ToString("N0")),
                new("Tổng tăng (+)", $"+{totalIncrease:N0}"),
                new("Tổng giảm (-)", $"-{totalDecrease:N0}"),
                new("Biến động ròng", netChange >= 0 ? $"+{netChange:N0}" : netChange.ToString("N0"))
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "BienDongTon",
                    $"Thẻ kho: {sku} - {productName}",
                    columns,
                    rows,
                    totalRow,
                    "Sản phẩm chưa có bản ghi biến động tồn kho.")
            ],
            Landscape: true);

        return BuildResult(spec, format, movements.Count);
    }

    public async Task<ExportOperationResult> ExportImportOrdersAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        ImportOrderFilterRequest? filter,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        if (hasInvalidFilterInput)
            return ExportOperationResult.Invalid("Điều kiện lọc phiếu nhập không hợp lệ. Vui lòng kiểm tra lại ngày hoặc nhà cung cấp.");

        var (filteredOrders, appliedFilter, filterError) = await orders.FilterImportOrdersAsync(filter);
        if (!string.IsNullOrWhiteSpace(filterError))
            return ExportOperationResult.Invalid(filterError);

        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);

        var filters = new List<ExportMetadataItem>();
        if (!string.IsNullOrEmpty(appliedFilter.Status))
            filters.Add(new("Trạng thái", OrderStatusDisplayName(appliedFilter.Status)));
        if (appliedFilter.FromDate.HasValue || appliedFilter.ToDate.HasValue)
            filters.Add(new("Khoảng ngày nhập", FormatDateRange(appliedFilter.FromDate, appliedFilter.ToDate)));
        if (appliedFilter.SupplierId.HasValue)
        {
            var supplier = (await suppliers.GetAllAsync())
                .FirstOrDefault(s => s.Id == appliedFilter.SupplierId.Value);
            filters.Add(new("Nhà cung cấp", supplier?.Name ?? $"#{appliedFilter.SupplierId.Value}"));
        }
        if (!string.IsNullOrWhiteSpace(appliedFilter.Keyword))
            filters.Add(new("Từ khóa", appliedFilter.Keyword));
        if (filters.Count == 0)
            filters.Add(new("Phạm vi", "Tất cả phiếu nhập kho"));

        var totalLines = filteredOrders.Sum(o => (long)(o.LineCount ?? 0));
        var totalQuantity = filteredOrders.Sum(o => (long)o.TotalQuantity);
        var totalAmount = filteredOrders.Sum(o => o.TotalAmount);

        var columns = new List<ExportColumn>
        {
            new("Mã phiếu", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new("Nhà cung cấp", ExportColumnAlignment.Left, ExportCellKind.Text, 2.0f),
            new("Ngày nhập", ExportColumnAlignment.Center, ExportCellKind.Date, 1.0f),
            new("Số dòng", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.8f),
            new("Tổng số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.0f),
            new("Tổng giá trị", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.3f),
            new("Trạng thái", ExportColumnAlignment.Center, ExportCellKind.Text, 1.0f)
        };

        var rows = filteredOrders.Select(order => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Text(order.Code),
            ExportCellValue.Text(order.SupplierName),
            ExportCellValue.Date(order.ImportDate),
            ExportCellValue.Integer(order.LineCount ?? 0),
            ExportCellValue.Integer(order.TotalQuantity),
            ExportCellValue.Currency(order.TotalAmount),
            ExportCellValue.Text(OrderStatusDisplayName(order.Status))
        ]).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{filteredOrders.Count:N0} phiếu"),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(totalLines),
            ExportCellValue.Integer(totalQuantity),
            ExportCellValue.Currency(totalAmount),
            ExportCellValue.Blank()
        ];

        var spec = new ExportDocumentSpec(
            FileBaseName: "danh-sach-phieu-nhap",
            Title: "Danh sách phiếu nhập kho",
            Subtitle: "Dữ liệu tra cứu phiếu nhập kho theo bộ lọc đã chọn (GMT+7)",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters: filters,
            Summary:
            [
                new("Tổng số phiếu", filteredOrders.Count.ToString("N0")),
                new("Tổng số lượng", totalQuantity.ToString("N0")),
                new("Tổng giá trị", $"{totalAmount:N0} ₫")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "PhieuNhap",
                    "Danh sách phiếu nhập kho",
                    columns,
                    rows,
                    totalRow,
                    "Không có phiếu nhập kho phù hợp với bộ lọc.")
            ],
            Landscape: true);

        return BuildResult(spec, format, filteredOrders.Count);
    }

    public async Task<ExportOperationResult> ExportProductImportHistoryAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        int? productId,
        string? status,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        if (hasInvalidFilterInput || productId is null or <= 0)
            return ExportOperationResult.Invalid(InvalidProductMessage);

        var (result, history, appliedStatus) = await orders.GetProductImportHistoryAsync(productId.Value, status, user);
        if (result == ProductImportHistoryResult.Forbidden)
            return ExportOperationResult.Forbidden();
        if (result == ProductImportHistoryResult.NotFound)
            return ExportOperationResult.NotFound(ProductNotFoundMessage);

        var product = await products.GetByIdAsync(productId.Value);
        if (product is null)
            return ExportOperationResult.NotFound(ProductNotFoundMessage);

        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);
        var totalQuantity = history.Sum(h => (long)h.Quantity);
        var totalAmount = history.Sum(h => h.LineTotal);

        var columns = new List<ExportColumn>
        {
            new("Mã phiếu nhập", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new("Ngày nhập", ExportColumnAlignment.Center, ExportCellKind.Date, 0.9f),
            new("Nhà cung cấp", ExportColumnAlignment.Left, ExportCellKind.Text, 1.7f),
            new("Số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.8f),
            new("Đơn giá nhập", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.1f),
            new("Thành tiền", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.2f),
            new("NSX / HSD", ExportColumnAlignment.Center, ExportCellKind.Text, 1.3f),
            new("Người tạo", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new("Trạng thái", ExportColumnAlignment.Center, ExportCellKind.Text, 0.9f)
        };

        var rows = history.Select(item =>
        {
            var expiryText = (item.ManufacturingDate, item.ExpiryDate) switch
            {
                (not null, not null) => $"NSX: {item.ManufacturingDate:dd/MM/yyyy} · HSD: {item.ExpiryDate:dd/MM/yyyy}",
                (not null, null) => $"NSX: {item.ManufacturingDate:dd/MM/yyyy}",
                (null, not null) => $"HSD: {item.ExpiryDate:dd/MM/yyyy}",
                _ => "—"
            };
            return (IReadOnlyList<ExportCellValue>)
            [
                ExportCellValue.Text(item.ImportCode),
                ExportCellValue.Date(item.ImportDate),
                ExportCellValue.Text(item.SupplierName),
                ExportCellValue.Integer(item.Quantity),
                ExportCellValue.Currency(item.UnitPrice),
                ExportCellValue.Currency(item.LineTotal),
                ExportCellValue.Text(expiryText),
                ExportCellValue.Text(item.CreatedByName),
                ExportCellValue.Text(OrderStatusDisplayName(item.Status))
            ];
        }).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{history.Count:N0} lần"),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(totalQuantity),
            ExportCellValue.Blank(),
            ExportCellValue.Currency(totalAmount),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Blank()
        ];

        var filters = new List<ExportMetadataItem>
        {
            new("Sản phẩm", $"{product.Sku} - {product.Name}"),
            new("Trạng thái", string.IsNullOrEmpty(appliedStatus) ? "Tất cả trạng thái" : OrderStatusDisplayName(appliedStatus))
        };

        var spec = new ExportDocumentSpec(
            FileBaseName: $"lich-su-nhap-{SanitizeFileSlug(product.Sku)}",
            Title: $"Lịch sử nhập kho sản phẩm — {product.Sku}",
            Subtitle: $"Sản phẩm: {product.Name} (GMT+7)",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters: filters,
            Summary:
            [
                new("Số lần nhập", history.Count.ToString("N0")),
                new("Tổng số lượng nhập", totalQuantity.ToString("N0")),
                new("Tổng giá trị nhập", $"{totalAmount:N0} ₫")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "LichSuNhapSP",
                    $"Lịch sử nhập sản phẩm {product.Sku}",
                    columns,
                    rows,
                    totalRow,
                    "Sản phẩm không có lịch sử nhập kho phù hợp.")
            ],
            Landscape: true);

        return BuildResult(spec, format, history.Count);
    }

    public async Task<ExportOperationResult> ExportExportOrdersAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        bool isDamaged,
        ExportOrderFilterRequest? filter,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null)
    {
        if (!CanExportReports(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        if (hasInvalidFilterInput)
            return ExportOperationResult.Invalid("Điều kiện lọc phiếu xuất không hợp lệ. Vui lòng kiểm tra lại định dạng ngày.");

        var (filteredOrders, appliedFilter, filterError) = await orders.FilterExportOrdersAsync(isDamaged, filter);
        if (!string.IsNullOrWhiteSpace(filterError))
            return ExportOperationResult.Invalid(filterError);

        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);

        var filters = new List<ExportMetadataItem>();
        if (isDamaged && !string.IsNullOrEmpty(appliedFilter.Type))
            filters.Add(new("Loại phiếu", ExportTypeDisplayName(appliedFilter.Type)));
        if (!string.IsNullOrEmpty(appliedFilter.Status))
            filters.Add(new("Trạng thái", OrderStatusDisplayName(appliedFilter.Status)));
        if (appliedFilter.FromDate.HasValue || appliedFilter.ToDate.HasValue)
            filters.Add(new("Khoảng ngày xuất", FormatDateRange(appliedFilter.FromDate, appliedFilter.ToDate)));
        if (!isDamaged && !string.IsNullOrWhiteSpace(appliedFilter.Destination))
            filters.Add(new("Nơi nhận", appliedFilter.Destination));
        if (!string.IsNullOrWhiteSpace(appliedFilter.Keyword))
            filters.Add(new("Từ khóa", appliedFilter.Keyword));
        if (filters.Count == 0)
            filters.Add(new("Phạm vi", isDamaged ? "Tất cả phiếu xuất hư hỏng / hết hạn" : "Tất cả phiếu xuất giao hàng"));

        var totalLines = filteredOrders.Sum(o => (long)(o.LineCount ?? 0));
        var totalQuantity = filteredOrders.Sum(o => (long)o.TotalQuantity);
        var totalAmount = filteredOrders.Sum(o => o.TotalAmount);

        var columns = new List<ExportColumn>
        {
            new("Mã phiếu", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new(isDamaged ? "Loại phiếu" : "Nơi nhận", ExportColumnAlignment.Left, ExportCellKind.Text, 1.9f),
            new(isDamaged ? "Ngày lập" : "Ngày xuất", ExportColumnAlignment.Center, ExportCellKind.Date, 1.0f),
            new("Số dòng", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.8f),
            new("Tổng số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.0f),
            new("Tổng giá trị", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.3f),
            new("Trạng thái", ExportColumnAlignment.Center, ExportCellKind.Text, 1.0f)
        };

        var rows = filteredOrders.Select(order => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Text(order.Code),
            ExportCellValue.Text(isDamaged ? ExportTypeDisplayName(order.Type) : order.Destination),
            ExportCellValue.Date(order.ExportDate),
            ExportCellValue.Integer(order.LineCount ?? 0),
            ExportCellValue.Integer(order.TotalQuantity),
            ExportCellValue.Currency(order.TotalAmount),
            ExportCellValue.Text(OrderStatusDisplayName(order.Status))
        ]).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{filteredOrders.Count:N0} phiếu"),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(totalLines),
            ExportCellValue.Integer(totalQuantity),
            ExportCellValue.Currency(totalAmount),
            ExportCellValue.Blank()
        ];

        var spec = new ExportDocumentSpec(
            FileBaseName: isDamaged ? "danh-sach-phieu-xuat-huy" : "danh-sach-phieu-xuat-giao-hang",
            Title: isDamaged ? "Danh sách phiếu xuất hư hỏng / hết hạn" : "Danh sách phiếu xuất giao hàng",
            Subtitle: "Dữ liệu tra cứu phiếu xuất kho theo bộ lọc đã chọn (GMT+7)",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters: filters,
            Summary:
            [
                new("Tổng số phiếu", filteredOrders.Count.ToString("N0")),
                new("Tổng số lượng", totalQuantity.ToString("N0")),
                new("Tổng giá trị", $"{totalAmount:N0} ₫")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    isDamaged ? "PhieuXuatHuy" : "PhieuXuatGiaoHang",
                    isDamaged ? "Danh sách phiếu xuất hư hỏng / hết hạn" : "Danh sách phiếu xuất giao hàng",
                    columns,
                    rows,
                    totalRow,
                    isDamaged ? "Không có phiếu hư hỏng / hết hạn phù hợp." : "Không có phiếu xuất giao hàng phù hợp.")
            ],
            Landscape: true);

        return BuildResult(spec, format, filteredOrders.Count);
    }

    public async Task<ExportOperationResult> ExportAuditLogsAsync(
        ClaimsPrincipal user,
        string? rawFormat,
        AuditLogFilterRequest? filter,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null,
        int maxRows = AuditLogService.DefaultExportMaxRows)
    {
        if (!CanExportAuditLogs(user))
            return ExportOperationResult.Forbidden();

        if (!TryParseFormat(rawFormat, out var format))
            return ExportOperationResult.Invalid(InvalidFormatMessage);

        var (result, items, appliedFilter, users, error, totalMatchingCount, appliedMaxRows) = await auditLogs.GetExportEntriesAsync(
            user, filter, hasInvalidFilterInput, maxRows);

        if (result == AuditLogQueryResult.Forbidden)
            return ExportOperationResult.Forbidden();

        if (!string.IsNullOrWhiteSpace(error))
            return ExportOperationResult.Invalid(error);

        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);
        var generatedBy = GetActorDisplayName(user);

        var filters = new List<ExportMetadataItem>();
        if (appliedFilter.UserId.HasValue)
        {
            var matched = users.FirstOrDefault(u => u.Id == appliedFilter.UserId.Value);
            filters.Add(new("Người dùng", matched is not null ? $"{matched.FullName} ({matched.Username})" : $"#{appliedFilter.UserId.Value}"));
        }
        if (!string.IsNullOrWhiteSpace(appliedFilter.Module))
            filters.Add(new("Module", AuditLogPolicy.GetModuleDisplay(appliedFilter.Module).Label));
        if (appliedFilter.FromDate.HasValue || appliedFilter.ToDate.HasValue)
            filters.Add(new("Khoảng thời gian (GMT+7)", FormatDateRange(appliedFilter.FromDate, appliedFilter.ToDate)));
        if (!string.IsNullOrWhiteSpace(appliedFilter.Keyword))
            filters.Add(new("Từ khóa", appliedFilter.Keyword));
        if (filters.Count == 0)
            filters.Add(new("Phạm vi", "Tất cả bản ghi Audit Log"));

        var columns = new List<ExportColumn>
        {
            new("Log ID", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.6f),
            new("Thời điểm (GMT+7)", ExportColumnAlignment.Center, ExportCellKind.DateTime, 1.3f),
            new("Người thực hiện", ExportColumnAlignment.Left, ExportCellKind.Text, 1.5f),
            new("Vai trò", ExportColumnAlignment.Center, ExportCellKind.Text, 0.8f),
            new("Module", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new("Hành động", ExportColumnAlignment.Left, ExportCellKind.Text, 1.3f),
            new("Thông tin liên quan", ExportColumnAlignment.Left, ExportCellKind.Text, 2.2f)
        };

        var rows = items.Select(item =>
        {
            var detailParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(item.ReferenceSummary))
                detailParts.Add(item.ReferenceSummary);
            foreach (var meta in item.MetadataDetails)
                detailParts.Add($"{meta.Label}: {meta.Value}");
            var detailText = detailParts.Count > 0 ? string.Join(" | ", detailParts) : "—";

            return (IReadOnlyList<ExportCellValue>)
            [
                ExportCellValue.Integer(item.Id),
                ExportCellValue.DateTimeText(InventoryService.FormatGmt7Timestamp(item.CreatedAt)),
                ExportCellValue.Text($"{item.UserFullName} (@{item.Username})"),
                ExportCellValue.Text(item.UserRole),
                ExportCellValue.Text(item.ModuleLabel),
                ExportCellValue.Text($"{item.ActionLabel} ({item.Action})"),
                ExportCellValue.Text(detailText)
            ];
        }).ToList();

        var isTruncated = totalMatchingCount > items.Count;
        var summary = new List<ExportSummaryItem>
        {
            new("Tổng số bản ghi xuất", items.Count.ToString("N0"))
        };
        if (isTruncated)
        {
            summary.Add(new("Tổng bản ghi khớp bộ lọc", totalMatchingCount.ToString("N0")));
            summary.Add(new(
                "Lưu ý giới hạn xuất",
                $"Đã cắt còn {items.Count:N0} / {totalMatchingCount:N0} bản ghi mới nhất (giới hạn tối đa {appliedMaxRows:N0} dòng/lần xuất). Vui lòng thu hẹp bộ lọc để xuất đầy đủ."));
        }

        var spec = new ExportDocumentSpec(
            FileBaseName: "nhat-ky-he-thong-audit-log",
            Title: "Nhật ký hệ thống (Audit Log)",
            Subtitle: isTruncated
                ? $"Dữ liệu chỉ đọc theo múi giờ GMT+7 · Đã cắt {items.Count:N0}/{totalMatchingCount:N0} bản ghi mới nhất (tối đa {appliedMaxRows:N0} dòng)"
                : "Dữ liệu chỉ đọc, bảo toàn lịch sử thao tác theo múi giờ GMT+7",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters: filters,
            Summary: summary,
            Sheets:
            [
                new ExportSheetSpec(
                    "AuditLog",
                    "Nhật ký hệ thống (Audit Log)",
                    columns,
                    rows,
                    null,
                    "Không có bản ghi Audit Log nào khớp điều kiện tra cứu.")
            ],
            Landscape: true);

        return BuildResult(spec, format, items.Count, isTruncated, totalMatchingCount);
    }

    private ExportDocumentSpec BuildMovementReportSpec(
        ReportViewModel report, string dateRangeText, DateTime generatedAtGmt7, string generatedBy)
    {
        var columns = new List<ExportColumn>
        {
            new("Ngày", ExportColumnAlignment.Center, ExportCellKind.Date, 1.0f),
            new("Loại", ExportColumnAlignment.Center, ExportCellKind.Text, 0.8f),
            new("Mã phiếu", ExportColumnAlignment.Left, ExportCellKind.Text, 1.2f),
            new("Nhà cung cấp / Nơi nhận", ExportColumnAlignment.Left, ExportCellKind.Text, 2.2f),
            new("Số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.0f),
            new("Giá trị", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.3f)
        };

        var rows = report.Movement.Select(row => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Date(row.Date),
            ExportCellValue.Text(row.Direction == "IN" ? "Nhập" : row.Type switch { "DELIVERY" => "Xuất giao hàng", "DAMAGE" => "Xuất hủy – Hư hỏng", "EXPIRED" => "Xuất hủy – Hết hạn", _ => "Xuất" }),
            ExportCellValue.Text(row.Reference),
            ExportCellValue.Text(row.Counterparty),
            ExportCellValue.Integer(row.Quantity),
            ExportCellValue.Currency(row.Amount)
        ]).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG LƯU CHUYỂN (NHẬP + XUẤT)"),
            ExportCellValue.Text($"{report.Movement.Count:N0} phiếu"),
            ExportCellValue.Text($"Nhập: {report.TotalImportQuantity:N0} | Xuất: {report.TotalExportQuantity:N0}"),
            ExportCellValue.Text($"GT Nhập: {report.TotalImportAmount:N0} ₫ | GT Xuất: {report.TotalExportAmount:N0} ₫"),
            ExportCellValue.Integer(report.TotalImportQuantity + report.TotalExportQuantity),
            ExportCellValue.Currency(report.TotalImportAmount + report.TotalExportAmount)
        ];

        return new ExportDocumentSpec(
            FileBaseName: "bao-cao-nhap-xuat-tong-hop",
            Title: "Báo cáo nhập – xuất tổng hợp",
            Subtitle: "Dữ liệu chỉ gồm các phiếu đã được duyệt (APPROVED) · Múi giờ GMT+7",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters:
            [
                new("Loại báo cáo", "Nhập – xuất tổng hợp"),
                new("Khoảng thời gian", dateRangeText)
            ],
            Summary:
            [
                new("Tổng nhập", $"{report.TotalImportQuantity:N0} ({report.TotalImportAmount:N0} ₫)"),
                new("Tổng xuất", $"{report.TotalExportQuantity:N0} ({report.TotalExportAmount:N0} ₫)"),
                new("Xuất giao hàng", $"{report.TotalDeliveryExportQuantity:N0} ({report.TotalDeliveryExportAmount:N0} ₫)"),
                new("Xuất hủy – Hư hỏng", $"{report.TotalDamageExportQuantity:N0} ({report.TotalDamageExportAmount:N0} ₫)"),
                new("Xuất hủy – Hết hạn", $"{report.TotalExpiredExportQuantity:N0} ({report.TotalExpiredExportAmount:N0} ₫)")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "NhapXuatTongHop",
                    "Báo cáo nhập – xuất tổng hợp",
                    columns,
                    rows,
                    totalRow,
                    "Không có dữ liệu nhập – xuất phù hợp với khoảng thời gian.")
            ],
            Landscape: true);
    }

    private ExportDocumentSpec BuildDeliveryReportSpec(
        ReportViewModel report, string dateRangeText, DateTime generatedAtGmt7, string generatedBy)
    {
        var columns = new List<ExportColumn>
        {
            new("Ngày", ExportColumnAlignment.Center, ExportCellKind.Date, 1.0f),
            new("Tháng", ExportColumnAlignment.Center, ExportCellKind.Text, 0.8f),
            new("Nơi nhận", ExportColumnAlignment.Left, ExportCellKind.Text, 1.8f),
            new("SKU", ExportColumnAlignment.Left, ExportCellKind.Text, 1.0f),
            new("Sản phẩm", ExportColumnAlignment.Left, ExportCellKind.Text, 2.0f),
            new("Số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 1.0f),
            new("Giá trị", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.3f)
        };

        var rows = report.Deliveries.Select(row => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Date(row.ExportDate),
            ExportCellValue.Text(row.ExportMonth),
            ExportCellValue.Text(row.Destination),
            ExportCellValue.Text(row.Sku),
            ExportCellValue.Text(row.ProductName),
            ExportCellValue.Integer(row.TotalQuantity ?? 0),
            ExportCellValue.Currency(row.TotalAmount ?? 0m)
        ]).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Blank(),
            ExportCellValue.Text($"{report.Deliveries.Count:N0} dòng"),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(report.TotalDeliveryQuantity),
            ExportCellValue.Currency(report.TotalDeliveryAmount)
        ];

        return new ExportDocumentSpec(
            FileBaseName: "bao-cao-xuat-theo-noi-nhan",
            Title: "Báo cáo xuất theo nơi nhận / sản phẩm",
            Subtitle: "Dữ liệu chỉ gồm các phiếu xuất giao hàng đã được duyệt · Múi giờ GMT+7",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters:
            [
                new("Loại báo cáo", "Xuất theo nơi nhận"),
                new("Khoảng thời gian", dateRangeText)
            ],
            Summary:
            [
                new("Tổng số lượng xuất giao hàng", report.TotalDeliveryQuantity.ToString("N0")),
                new("Tổng giá trị xuất giao hàng", $"{report.TotalDeliveryAmount:N0} ₫")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "XuatTheoNoiNhan",
                    "Báo cáo xuất theo nơi nhận / sản phẩm",
                    columns,
                    rows,
                    totalRow,
                    "Không có dữ liệu xuất giao hàng phù hợp với khoảng thời gian.")
            ],
            Landscape: true);
    }

    private ExportDocumentSpec BuildDamageExpiredReportSpec(
        ReportViewModel report, string dateRangeText, DateTime generatedAtGmt7, string generatedBy)
    {
        var columns = new List<ExportColumn>
        {
            new("Ngày", ExportColumnAlignment.Center, ExportCellKind.Date, 0.9f),
            new("Mã phiếu", ExportColumnAlignment.Left, ExportCellKind.Text, 1.1f),
            new("Loại", ExportColumnAlignment.Center, ExportCellKind.Text, 0.9f),
            new("SKU", ExportColumnAlignment.Left, ExportCellKind.Text, 1.0f),
            new("Sản phẩm", ExportColumnAlignment.Left, ExportCellKind.Text, 1.8f),
            new("Lý do", ExportColumnAlignment.Left, ExportCellKind.Text, 1.8f),
            new("Số lượng", ExportColumnAlignment.Right, ExportCellKind.Integer, 0.9f),
            new("Giá trị", ExportColumnAlignment.Right, ExportCellKind.Currency, 1.2f)
        };

        var rows = report.DamageExpired.Select(row => (IReadOnlyList<ExportCellValue>)
        [
            ExportCellValue.Date(row.ExportDate),
            ExportCellValue.Text(row.Code),
            ExportCellValue.Text(string.Equals(row.Type, "DAMAGE", StringComparison.OrdinalIgnoreCase) ? "Hư hỏng" : "Hết hạn"),
            ExportCellValue.Text(row.Sku),
            ExportCellValue.Text(row.ProductName),
            ExportCellValue.Text(row.Reason),
            ExportCellValue.Integer(row.Quantity),
            ExportCellValue.Currency(row.Amount ?? 0m)
        ]).ToList();

        IReadOnlyList<ExportCellValue> totalRow =
        [
            ExportCellValue.Text("TỔNG CỘNG"),
            ExportCellValue.Text($"{report.DamageExpired.Count:N0} dòng"),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Blank(),
            ExportCellValue.Integer(report.TotalDamageExpiredQuantity),
            ExportCellValue.Currency(report.TotalDamageExpiredAmount)
        ];

        return new ExportDocumentSpec(
            FileBaseName: "bao-cao-hang-hu-hong-het-han",
            Title: "Báo cáo hàng xuất do hư hỏng / hết hạn",
            Subtitle: "Dữ liệu chỉ gồm các phiếu xuất hủy đã được duyệt · Múi giờ GMT+7",
            GeneratedAtGmt7: generatedAtGmt7,
            GeneratedBy: generatedBy,
            Filters:
            [
                new("Loại báo cáo", "Hàng hư hỏng / hết hạn"),
                new("Khoảng thời gian", dateRangeText)
            ],
            Summary:
            [
                new("Tổng số lượng hư hỏng / hết hạn", report.TotalDamageExpiredQuantity.ToString("N0")),
                new("Tổng giá trị hư hỏng / hết hạn", $"{report.TotalDamageExpiredAmount:N0} ₫")
            ],
            Sheets:
            [
                new ExportSheetSpec(
                    "HangHuHongHetHan",
                    "Báo cáo hàng xuất do hư hỏng / hết hạn",
                    columns,
                    rows,
                    totalRow,
                    "Không có dữ liệu hàng hư hỏng / hết hạn phù hợp với khoảng thời gian.")
            ],
            Landscape: true);
    }

    private ExportOperationResult BuildResult(
        ExportDocumentSpec spec,
        ExportFileFormat format,
        int rowCount,
        bool isTruncated = false,
        int? totalMatchingCount = null)
    {
        var bytes = builder.Build(spec, format);
        var extension = format == ExportFileFormat.Excel ? "xlsx" : "pdf";
        var contentType = format == ExportFileFormat.Excel ? ExcelContentType : PdfContentType;
        var timestamp = spec.GeneratedAtGmt7.ToString("yyyyMMdd_HHmmss");
        var fileName = $"{SanitizeFileSlug(spec.FileBaseName)}_{timestamp}.{extension}";

        return ExportOperationResult.Success(new ExportFilePayload(
            bytes, contentType, fileName, format, rowCount, isTruncated, totalMatchingCount));
    }

    private static string GetActorDisplayName(ClaimsPrincipal user)
    {
        var fullName = user.FindFirstValue(ClaimTypes.Name);
        var role = user.FindFirstValue(ClaimTypes.Role);
        if (!string.IsNullOrWhiteSpace(fullName) && !string.IsNullOrWhiteSpace(role))
            return $"{fullName} ({role})";
        return string.IsNullOrWhiteSpace(fullName) ? (role ?? "Người dùng") : fullName;
    }

    private static string FormatDateRange(DateOnly? fromDate, DateOnly? toDate) => (fromDate, toDate) switch
    {
        (not null, not null) => $"Từ {fromDate:dd/MM/yyyy} đến {toDate:dd/MM/yyyy}",
        (not null, null) => $"Từ {fromDate:dd/MM/yyyy}",
        (null, not null) => $"Đến {toDate:dd/MM/yyyy}",
        _ => "Tất cả thời gian"
    };

    private static string OrderStatusDisplayName(string? status) =>
        (status?.Trim().ToUpperInvariant()) switch
        {
            "DRAFT" => "Nháp",
            "PENDING" => "Chờ duyệt",
            "APPROVED" => "Đã duyệt",
            "REJECTED" => "Bị từ chối",
            "CANCELLED" => "Đã hủy",
            _ => string.IsNullOrWhiteSpace(status) ? "—" : status.Trim()
        };

    private static string ExportTypeDisplayName(string? type) =>
        (type?.Trim().ToUpperInvariant()) switch
        {
            "DELIVERY" => "Xuất giao hàng",
            "DAMAGE" => "Hư hỏng (DAMAGE)",
            "EXPIRED" => "Hết hạn (EXPIRED)",
            _ => string.IsNullOrWhiteSpace(type) ? "—" : type.Trim()
        };

    private static string SanitizeFileSlug(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "export";
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
                sb.Append(char.ToLowerInvariant(ch));
            else if (ch is ' ' or '.' or '/')
                sb.Append('-');
        }
        var slug = sb.ToString().Trim('-', '_');
        return string.IsNullOrEmpty(slug) ? "export" : slug;
    }
}
