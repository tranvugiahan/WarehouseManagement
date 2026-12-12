using System.Globalization;
using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using UglyToad.PdfPig;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal sealed class CheckReportStore : IReportStore
{
    public List<VImportOrderTotal> Imports { get; set; } = [];
    public List<VExportOrderTotal> Exports { get; set; } = [];
    public List<VExportByDestination> Deliveries { get; set; } = [];
    public List<VDamageExpiredReport> DamageExpired { get; set; } = [];

    public Task<List<VImportOrderTotal>> GetApprovedImportTotalsAsync(DateOnly? fromDate, DateOnly? toDate) =>
        Task.FromResult(Imports.ToList());

    public Task<List<VExportOrderTotal>> GetApprovedExportTotalsAsync(DateOnly? fromDate, DateOnly? toDate) =>
        Task.FromResult(Exports.ToList());

    public Task<List<VExportByDestination>> GetExportByDestinationAsync(DateOnly? fromDate, DateOnly? toDate) =>
        Task.FromResult(Deliveries.ToList());

    public Task<List<VDamageExpiredReport>> GetDamageExpiredReportsAsync(DateOnly? fromDate, DateOnly? toDate) =>
        Task.FromResult(DamageExpired.ToList());
}

internal sealed class CheckAuditLogStore : IAuditLogStore
{
    public List<AuditLog> Logs { get; set; } = [];
    public List<AuditLogUserOption> Users { get; set; } = [];
    public Dictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo> References { get; set; } = [];

    public Task<AuditLogQueryPage> QueryAsync(AuditLogFilterRequest filter)
    {
        var filtered = AuditLogPolicy.ApplyFilter(Logs.AsQueryable(), filter)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .ToList();
        var total = filtered.Count;
        var pageSize = filter.PageSize;
        var totalPages = total == 0 ? 1 : (int)Math.Ceiling(total / (double)pageSize);
        var page = Math.Clamp(filter.Page, 1, totalPages);
        var items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new AuditLogQueryPage(items, total, page, pageSize));
    }

    public Task<IReadOnlyList<AuditLog>> QueryAllForExportAsync(AuditLogFilterRequest filter, int maxRows = 5000)
    {
        var items = AuditLogPolicy.ApplyFilter(Logs.AsQueryable(), filter)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Take(maxRows)
            .ToList();
        return Task.FromResult<IReadOnlyList<AuditLog>>(items);
    }

    public Task<IReadOnlyList<AuditLogUserOption>> GetFilterUsersAsync() =>
        Task.FromResult<IReadOnlyList<AuditLogUserOption>>(Users.ToList());

    public Task<IReadOnlyList<string>> GetDistinctModulesAsync() =>
        Task.FromResult<IReadOnlyList<string>>(Logs.Select(l => l.Module).Distinct().ToList());

    public Task<IReadOnlyDictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo>> ResolveReferencesAsync(
        IReadOnlyList<AuditLog> logs) =>
        Task.FromResult<IReadOnlyDictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo>>(References);
}

internal static class ExportChecks
{
    private sealed class SimpleProductStore(List<Product> products) : IProductStore
    {
        public Task<List<Product>> GetAllAsync() => Task.FromResult(products.ToList());
        public Task<List<Product>> GetActiveAsync() => Task.FromResult(products.Where(p => p.Status == "ACTIVE").ToList());
        public Task<Product?> GetByIdAsync(int id) => Task.FromResult(products.FirstOrDefault(p => p.Id == id));
        public Task<Product?> GetActiveByIdAsync(int id) => Task.FromResult(products.FirstOrDefault(p => p.Id == id && p.Status == "ACTIVE"));
        public Task<Product?> GetForUpdateAsync(int id) => GetByIdAsync(id);
        public Task<bool> SkuOrBarcodeExistsAsync(string sku, string? barcode, int? exceptId = null) => Task.FromResult(false);
        public Task<bool> CategoryIsActiveAsync(int categoryId) => Task.FromResult(true);
        public Task<bool> UnitIsActiveAsync(int unitId) => Task.FromResult(true);
        public Task<bool> DeactivateAsync(int id) => Task.FromResult(false);
        public Task<bool> ActivateAsync(int id) => Task.FromResult(false);
        public Task<bool> TryCreateAsync(Product product) => Task.FromResult(false);
        public Task<bool> TrySaveChangesAsync() => Task.FromResult(false);
    }

    private sealed class SimpleSupplierStore(List<Supplier> suppliers) : ISupplierStore
    {
        public Task<List<Supplier>> GetAllAsync() => Task.FromResult(suppliers.ToList());
        public Task<Supplier?> GetByIdAsync(int id) => Task.FromResult(suppliers.FirstOrDefault(s => s.Id == id));
        public Task<Supplier> CreateAsync(Supplier supplier) => Task.FromResult(supplier);
        public Task SaveChangesAsync() => Task.CompletedTask;
    }

    private sealed class ExportChecksDbContext(DbContextOptions<WarehouseDbContext> options) : WarehouseDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<VImportOrderTotal>().ToInMemoryQuery(() =>
                ImportOrders.Select(o => new VImportOrderTotal
                {
                    Id = o.Id,
                    Code = o.Code,
                    ImportDate = o.ImportDate,
                    Status = o.Status,
                    SupplierId = o.SupplierId,
                    SupplierName = o.Supplier.Name,
                    LineCount = o.ImportOrderDetails.Count,
                    TotalQuantity = o.ImportOrderDetails.Sum(d => d.Quantity),
                    TotalAmount = o.ImportOrderDetails.Sum(d => d.Quantity * d.UnitPrice)
                }));
            modelBuilder.Entity<VExportOrderTotal>().ToInMemoryQuery(() =>
                ExportOrders.Select(o => new VExportOrderTotal
                {
                    Id = o.Id,
                    Code = o.Code,
                    Type = o.Type,
                    Destination = o.Destination,
                    ExportDate = o.ExportDate,
                    Status = o.Status,
                    LineCount = o.ExportOrderDetails.Count,
                    TotalQuantity = o.ExportOrderDetails.Sum(d => d.Quantity),
                    TotalAmount = o.ExportOrderDetails.Sum(d => d.Quantity * d.UnitPrice)
                }));
        }
    }

    public static async Task RunAsync()
    {
        var utcNow = new DateTimeOffset(2026, 12, 12, 8, 30, 45, TimeSpan.Zero); // 15:30:45 GMT+7
        var expectedTimestamp = "12/12/2026 15:30:45";

        var admin = MakeUser(1, "Nguyễn Văn Hưng", "ADMIN");
        var manager = MakeUser(2, "Trần Thị Minh", "MANAGER");
        var employee = MakeUser(3, "Lê Minh Nhân", "EMPLOYEE");
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var reportStore = CreateSampleReportStore();
        var inventoryStore = CreateSampleInventoryStore();
        var auditStore = CreateSampleAuditStore();
        var products = new List<Product>
        {
            new() { Id = 1, Sku = "DRK-001", Name = "Nước suối đóng chai 500ml", Status = "ACTIVE", HasExpiry = true },
            new() { Id = 2, Sku = "DRY-002", Name = "Mì gói đặc biệt", Status = "ACTIVE", HasExpiry = false }
        };
        var suppliers = new List<Supplier>
        {
            new() { Id = 10, Name = "Nhà cung cấp Đà Nẵng", Status = "ACTIVE" }
        };

        var dbOptions = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase("ExportChecks-" + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new ExportChecksDbContext(dbOptions);
        SeedOrderEntities(db);

        var exportService = new ExportService(
            new ReportService(reportStore),
            new InventoryService(inventoryStore),
            new OrderService(new OrderRepository(db)),
            new AuditLogService(auditStore),
            new ProductService(new SimpleProductStore(products)),
            new SupplierService(new SimpleSupplierStore(suppliers)),
            new ExportFileBuilder());

        await CheckAuthorizationAsync(exportService, employee, manager, anonymous);
        await CheckValidationErrorsAsync(exportService, admin);
        await CheckReportExportsAsync(exportService, admin, manager, utcNow, expectedTimestamp);
        await CheckInventoryAndMovementExportsAsync(exportService, manager, utcNow, expectedTimestamp);
        await CheckOrderAndAuditExportsAsync(exportService, admin, manager, utcNow, expectedTimestamp);

        Console.WriteLine("PASS: Excel/PDF export generation, Vietnamese UTF-8, GMT+7, filtering, and RBAC checks (BL45-01, BL45-02)");
    }

    private static async Task CheckAuthorizationAsync(
        ExportService exportService,
        ClaimsPrincipal employee,
        ClaimsPrincipal manager,
        ClaimsPrincipal anonymous)
    {
        foreach (var blocked in new[] { employee, anonymous })
        {
            Require((await exportService.ExportReportAsync(blocked, "xlsx", ReportKind.Movement, null, null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting reports.");
            Require((await exportService.ExportInventoryAsync(blocked, "pdf", null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting inventory.");
            Require((await exportService.ExportStockMovementsAsync(blocked, "xlsx", 1)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting stock movements.");
            Require((await exportService.ExportImportOrdersAsync(blocked, "xlsx", null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting import orders.");
            Require((await exportService.ExportProductImportHistoryAsync(blocked, "pdf", 1, null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting product import history.");
            Require((await exportService.ExportExportOrdersAsync(blocked, "xlsx", false, null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting delivery export orders.");
            Require((await exportService.ExportExportOrdersAsync(blocked, "pdf", true, null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting damaged export orders.");
            Require((await exportService.ExportAuditLogsAsync(blocked, "xlsx", null)).Status == ExportOperationStatus.Forbidden,
                "Employee/anonymous should be blocked from exporting audit logs.");
        }

        // Manager must also be blocked from AuditLog export (Admin-only)
        Require((await exportService.ExportAuditLogsAsync(manager, "xlsx", null)).Status == ExportOperationStatus.Forbidden,
            "Manager should be blocked from exporting Audit Logs (Admin only).");
    }

    private static async Task CheckValidationErrorsAsync(ExportService exportService, ClaimsPrincipal admin)
    {
        var invalidFmt = await exportService.ExportReportAsync(admin, "csv", ReportKind.Movement, null, null);
        Require(invalidFmt.Status == ExportOperationStatus.InvalidInput &&
                invalidFmt.ErrorMessage == ExportService.InvalidFormatMessage,
            "Unsupported export format should return clear invalid format message.");

        var missingFmt = await exportService.ExportInventoryAsync(admin, " ", null);
        Require(missingFmt.Status == ExportOperationStatus.InvalidInput &&
                missingFmt.ErrorMessage == ExportService.InvalidFormatMessage,
            "Blank export format should return clear invalid format message.");

        var badDates = await exportService.ExportReportAsync(
            admin, "xlsx", ReportKind.Movement, new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 1));
        Require(badDates.Status == ExportOperationStatus.InvalidInput &&
                badDates.ErrorMessage == OrderFilterPolicy.InvalidDateRangeMessage,
            "Reversed report date range should return invalid date range message.");

        var badKind = await exportService.ExportReportAsync(
            admin, "pdf", (ReportKind)999, null, null);
        Require(badKind.Status == ExportOperationStatus.InvalidInput &&
                badKind.ErrorMessage == ReportService.InvalidFilterMessage,
            "Undefined ReportKind should return invalid report filter message.");

        var badProduct = await exportService.ExportStockMovementsAsync(admin, "xlsx", 0);
        Require(badProduct.Status == ExportOperationStatus.InvalidInput &&
                badProduct.ErrorMessage == ExportService.InvalidProductMessage,
            "Non-positive productId for stock movement export should return InvalidInput.");

        var missingProduct = await exportService.ExportStockMovementsAsync(admin, "pdf", 999);
        Require(missingProduct.Status == ExportOperationStatus.NotFound &&
                missingProduct.ErrorMessage == ExportService.ProductNotFoundMessage,
            "Missing productId for stock movement export should return NotFound.");
    }

    private static async Task CheckReportExportsAsync(
        ExportService exportService,
        ClaimsPrincipal admin,
        ClaimsPrincipal manager,
        DateTimeOffset utcNow,
        string expectedTimestamp)
    {
        // 1. Movement report (filtered to Dec 2026 so Nov row is excluded, plus draft row excluded)
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 31);

        var moveXlsx = await exportService.ExportReportAsync(admin, "xlsx", ReportKind.Movement, from, to, false, utcNow);
        Require(moveXlsx.Status == ExportOperationStatus.Succeeded && moveXlsx.File is not null, "Movement Excel export failed.");
        Require(moveXlsx.File!.ContentType == ExportService.ExcelContentType && moveXlsx.File.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase),
            "Movement Excel metadata mismatch.");
        Require(moveXlsx.File.RowCount == 2, $"Expected 2 filtered movement rows, got {moveXlsx.File.RowCount}.");
        AssertValidZipMagic(moveXlsx.File.Content);

        using (var wb = new XLWorkbook(new MemoryStream(moveXlsx.File.Content)))
        {
            var ws = wb.Worksheet("NhapXuatTongHop");
            var allText = ReadAllWorksheetText(ws);
            Require(allText.Contains("Báo cáo nhập – xuất tổng hợp"), "Excel missing Vietnamese movement report title.");
            Require(allText.Contains($"{expectedTimestamp} (GMT+7)"), "Excel missing GMT+7 export timestamp.");
            Require(allText.Contains("Nhà cung cấp Đà Nẵng") && allText.Contains("Chi nhánh Hà Nội"),
                "Excel missing Vietnamese counterparty names.");
            Require(!allText.Contains("PN-DRAFT") && !allText.Contains("PN-NOV"),
                "Excel leaked unapproved or out-of-range movement row.");

            // Header row is row 6; data rows are 7 and 8; total row is 9
            Require(ws.Cell(6, 1).GetString() == "Ngày" && ws.Cell(6, 6).GetString() == "Giá trị",
                "Movement Excel header row mismatch.");
            Require(ws.Cell(9, 1).GetString() == "TỔNG CỘNG", "Movement Excel missing total row.");
            Require(ws.Cell(9, 5).GetValue<decimal>() == 140m && ws.Cell(9, 6).GetValue<decimal>() == 1_900_000m,
                "Movement Excel numeric totals did not match source (100+40=140, 1,200,000+700,000=1,900,000).");
        }

        var movePdf = await exportService.ExportReportAsync(manager, "pdf", ReportKind.Movement, from, to, false, utcNow);
        Require(movePdf.Status == ExportOperationStatus.Succeeded && movePdf.File is not null, "Movement PDF export failed for Manager.");
        Require(movePdf.File!.ContentType == ExportService.PdfContentType && movePdf.File.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
            "Movement PDF metadata mismatch.");
        var movePdfText = ExtractPdfTextAndAssertMagic(movePdf.File.Content);
        Require(movePdfText.Contains("Báo cáo nhập – xuất tổng hợp"), "Movement PDF missing Vietnamese title.");
        Require(movePdfText.Contains($"{expectedTimestamp} (GMT+7)"), "Movement PDF missing GMT+7 timestamp.");
        Require(movePdfText.Contains("Nhà cung cấp Đà Nẵng") && movePdfText.Contains("Chi nhánh Hà Nội"),
            "Movement PDF corrupted Vietnamese characters.");
        Require(movePdfText.Contains("1,200,000") || movePdfText.Contains("1.200.000"),
            "Movement PDF missing import amount total.");

        // 2. Delivery report
        var deliveryPdf = await exportService.ExportReportAsync(admin, "pdf", ReportKind.Delivery, null, null, false, utcNow);
        Require(deliveryPdf.Status == ExportOperationStatus.Succeeded && deliveryPdf.File is not null && deliveryPdf.File.RowCount == 2,
            "Delivery PDF export failed.");
        var deliveryText = ExtractPdfTextAndAssertMagic(deliveryPdf.File!.Content);
        Require(deliveryText.Contains("Báo cáo xuất theo nơi nhận / sản phẩm") && deliveryText.Contains("Nước suối đóng chai 500ml"),
            "Delivery PDF missing expected Vietnamese product/title text.");

        // 3. Damage/Expired report
        var damageXlsx = await exportService.ExportReportAsync(admin, "xlsx", ReportKind.DamageExpired, null, null, false, utcNow);
        Require(damageXlsx.Status == ExportOperationStatus.Succeeded && damageXlsx.File is not null && damageXlsx.File.RowCount == 2,
            "DamageExpired Excel export failed.");
        using (var wb = new XLWorkbook(new MemoryStream(damageXlsx.File!.Content)))
        {
            var ws = wb.Worksheet("HangHuHongHetHan");
            var text = ReadAllWorksheetText(ws);
            Require(text.Contains("Hư hỏng") && text.Contains("Hết hạn") && text.Contains("Bao bì bị rách ẩm mốc"),
                "DamageExpired Excel missing Vietnamese labels/reason.");
            Require(ws.Cell(9, 7).GetValue<decimal>() == 15m && ws.Cell(9, 8).GetValue<decimal>() == 225_000m,
                "DamageExpired Excel totals mismatch.");
        }
    }

    private static async Task CheckInventoryAndMovementExportsAsync(
        ExportService exportService,
        ClaimsPrincipal manager,
        DateTimeOffset utcNow,
        string expectedTimestamp)
    {
        var invXlsx = await exportService.ExportInventoryAsync(
            manager, "xlsx", new InventoryFilterRequest { CategoryId = 10 }, false, utcNow);
        Require(invXlsx.Status == ExportOperationStatus.Succeeded && invXlsx.File is not null && invXlsx.File.RowCount == 1,
            "Filtered inventory Excel export failed.");
        AssertValidZipMagic(invXlsx.File!.Content);
        using (var wb = new XLWorkbook(new MemoryStream(invXlsx.File.Content)))
        {
            Require(wb.Worksheets.Contains("TonKho") && wb.Worksheets.Contains("TongHopNhomHang"),
                "Inventory Excel must contain TonKho and TongHopNhomHang sheets.");
            var ws = wb.Worksheet("TonKho");
            var text = ReadAllWorksheetText(ws);
            Require(text.Contains("Nước suối đóng chai 500ml") && text.Contains("Đồ uống") && !text.Contains("Mì gói đặc biệt"),
                "Inventory Excel filter did not isolate category 10.");
            var catWs = wb.Worksheet("TongHopNhomHang");
            Require(catWs.Cell(7, 3).GetValue<decimal>() == 45m && catWs.Cell(7, 4).GetValue<decimal>() == 180_000m,
                "Inventory category summary sheet totals mismatch.");
        }

        var movePdf = await exportService.ExportStockMovementsAsync(manager, "pdf", 1, false, utcNow);
        Require(movePdf.Status == ExportOperationStatus.Succeeded && movePdf.File is not null && movePdf.File.RowCount == 2,
            "Stock movement PDF export failed.");
        var moveText = ExtractPdfTextAndAssertMagic(movePdf.File!.Content);
        Require(moveText.Contains("DRK-001") && moveText.Contains("Nước suối đóng chai 500ml"),
            "Stock movement PDF missing product identity.");
        // Movement UTC 2026-12-10 01:15:00Z -> GMT+7 10/12/2026 08:15:00
        Require(moveText.Contains("10/12/2026 08:15:00") && moveText.Contains($"{expectedTimestamp} (GMT+7)"),
            "Stock movement PDF did not convert timestamps to GMT+7.");
    }

    private static async Task CheckOrderAndAuditExportsAsync(
        ExportService exportService,
        ClaimsPrincipal admin,
        ClaimsPrincipal manager,
        DateTimeOffset utcNow,
        string expectedTimestamp)
    {
        var importXlsx = await exportService.ExportImportOrdersAsync(
            manager, "xlsx", new ImportOrderFilterRequest { Status = "APPROVED" }, false, utcNow);
        Require(importXlsx.Status == ExportOperationStatus.Succeeded && importXlsx.File is not null && importXlsx.File.RowCount == 1,
            "Import order Excel export failed.");
        AssertValidZipMagic(importXlsx.File!.Content);

        var exportPdf = await exportService.ExportExportOrdersAsync(
            manager, "pdf", false, new ExportOrderFilterRequest { Destination = "Hà Nội" }, false, utcNow);
        Require(exportPdf.Status == ExportOperationStatus.Succeeded && exportPdf.File is not null && exportPdf.File.RowCount == 1,
            "Delivery export order PDF export failed.");
        var exportText = ExtractPdfTextAndAssertMagic(exportPdf.File!.Content);
        Require(exportText.Contains("PX-2026-001") && exportText.Contains("Chi nhánh Hà Nội"),
            "Delivery export order PDF missing filtered order.");

        var damagedXlsx = await exportService.ExportExportOrdersAsync(
            admin, "xlsx", true, new ExportOrderFilterRequest { Type = "EXPIRED" }, false, utcNow);
        Require(damagedXlsx.Status == ExportOperationStatus.Succeeded && damagedXlsx.File is not null && damagedXlsx.File.RowCount == 1,
            "Damaged export order Excel export failed.");

        var prodHistPdf = await exportService.ExportProductImportHistoryAsync(
            manager, "pdf", 1, "APPROVED", false, utcNow);
        Require(prodHistPdf.Status == ExportOperationStatus.Succeeded && prodHistPdf.File is not null && prodHistPdf.File.RowCount == 1,
            "Product import history PDF export failed.");
        var prodHistText = ExtractPdfTextAndAssertMagic(prodHistPdf.File!.Content);
        Require(prodHistText.Contains("PN-2026-001") && prodHistText.Contains("Nhà cung cấp Đà Nẵng"),
            "Product import history PDF missing Vietnamese supplier or order code.");

        var auditXlsx = await exportService.ExportAuditLogsAsync(
            admin, "xlsx", new AuditLogFilterRequest { Module = "IMPORT" }, false, utcNow);
        Require(auditXlsx.Status == ExportOperationStatus.Succeeded && auditXlsx.File is not null && auditXlsx.File.RowCount == 1,
            "Audit log Excel export failed.");
        using (var wb = new XLWorkbook(new MemoryStream(auditXlsx.File!.Content)))
        {
            var text = ReadAllWorksheetText(wb.Worksheet("AuditLog"));
            Require(text.Contains("Nguyễn Văn Hưng") && text.Contains("Duyệt phiếu") && text.Contains("Phiếu nhập PN-2026-001"),
                "Audit log Excel missing Vietnamese actor/action/reference.");
            Require(text.Contains($"{expectedTimestamp} (GMT+7)"), "Audit log Excel missing GMT+7 timestamp.");
        }

        var auditPdf = await exportService.ExportAuditLogsAsync(admin, "pdf", null, false, utcNow);
        Require(auditPdf.Status == ExportOperationStatus.Succeeded && auditPdf.File is not null && auditPdf.File.RowCount == 2,
            "Audit log PDF export failed.");
        var auditPdfText = ExtractPdfTextAndAssertMagic(auditPdf.File!.Content);
        Require(auditPdfText.Contains("Nhật ký hệ thống (Audit Log)") && auditPdfText.Contains("Nguyễn Văn Hưng"),
            "Audit log PDF missing Vietnamese title/actor.");
    }

    public static void AssertValidZipMagic(byte[] bytes)
    {
        Require(bytes.Length > 100 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04,
            "Excel output does not have valid .xlsx (ZIP) magic bytes.");
    }

    public static string ExtractPdfTextAndAssertMagic(byte[] bytes)
    {
        Require(bytes.Length > 200 &&
                bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46 && bytes[4] == 0x2D,
            "PDF output does not have valid %PDF- magic bytes.");
        using var doc = PdfDocument.Open(bytes);
        Require(doc.NumberOfPages >= 1, "PDF document contains zero pages.");
        var sb = new StringBuilder();
        foreach (var page in doc.GetPages())
            sb.AppendLine(page.Text);
        return sb.ToString();
    }

    public static string ReadAllWorksheetText(IXLWorksheet ws)
    {
        var sb = new StringBuilder();
        var range = ws.RangeUsed();
        if (range is null) return string.Empty;
        foreach (var cell in range.CellsUsed())
            sb.Append(cell.GetFormattedString(CultureInfo.InvariantCulture)).Append(' ');
        return sb.ToString();
    }

    internal static CheckReportStore CreateSampleReportStore() => new()
    {
        Imports =
        [
            new() { Id = 1, Code = "PN-2026-001", ImportDate = new DateOnly(2026, 12, 10), Status = "APPROVED", SupplierId = 10, SupplierName = "Nhà cung cấp Đà Nẵng", LineCount = 2, TotalQuantity = 100, TotalAmount = 1_200_000m },
            new() { Id = 2, Code = "PN-DRAFT", ImportDate = new DateOnly(2026, 12, 11), Status = "DRAFT", SupplierId = 10, SupplierName = "Nhà cung cấp Đà Nẵng", LineCount = 1, TotalQuantity = 50, TotalAmount = 500_000m },
            new() { Id = 3, Code = "PN-NOV", ImportDate = new DateOnly(2026, 11, 20), Status = "APPROVED", SupplierId = 10, SupplierName = "Nhà cung cấp Đà Nẵng", LineCount = 1, TotalQuantity = 20, TotalAmount = 200_000m }
        ],
        Exports =
        [
            new() { Id = 10, Code = "PX-2026-001", Type = "DELIVERY", Destination = "Chi nhánh Hà Nội", ExportDate = new DateOnly(2026, 12, 11), Status = "APPROVED", LineCount = 1, TotalQuantity = 40, TotalAmount = 700_000m }
        ],
        Deliveries =
        [
            new() { Destination = "Chi nhánh Hà Nội", ExportMonth = "2026-12", ExportDate = new DateOnly(2026, 12, 11), ProductId = 1, Sku = "DRK-001", ProductName = "Nước suối đóng chai 500ml", TotalQuantity = 30, TotalAmount = 450_000m },
            new() { Destination = "Đại lý Cần Thơ", ExportMonth = "2026-12", ExportDate = new DateOnly(2026, 12, 12), ProductId = 2, Sku = "DRY-002", ProductName = "Mì gói đặc biệt", TotalQuantity = 10, TotalAmount = 250_000m }
        ],
        DamageExpired =
        [
            new() { ExportOrderId = 20, Code = "PH-2026-001", Type = "DAMAGE", ExportDate = new DateOnly(2026, 12, 9), Reason = "Bao bì bị rách ẩm mốc", ProductId = 1, Sku = "DRK-001", ProductName = "Nước suối đóng chai 500ml", Quantity = 10, Amount = 150_000m },
            new() { ExportOrderId = 21, Code = "PH-2026-002", Type = "EXPIRED", ExportDate = new DateOnly(2026, 12, 11), Reason = "Hết hạn sử dụng lô cũ", ProductId = 2, Sku = "DRY-002", ProductName = "Mì gói đặc biệt", Quantity = 5, Amount = 75_000m }
        ]
    };

    internal static CheckInventoryStore CreateSampleInventoryStore() => new()
    {
        Rows =
        [
            new()
            {
                ProductId = 1, Sku = "DRK-001", Barcode = "893000100001", ProductName = "Nước suối đóng chai 500ml",
                CategoryId = 10, CategoryName = "Đồ uống", UnitName = "Chai", ProductStatus = "ACTIVE",
                Quantity = 45, MinimumStock = 10, IsLowStock = false, CostPrice = 4_000m, StockValue = 180_000m,
                UpdatedAt = new DateTime(2026, 12, 10, 1, 15, 0, DateTimeKind.Utc)
            },
            new()
            {
                ProductId = 2, Sku = "DRY-002", Barcode = "893000100002", ProductName = "Mì gói đặc biệt",
                CategoryId = 20, CategoryName = "Thực phẩm khô", UnitName = "Thùng", ProductStatus = "ACTIVE",
                Quantity = 20, MinimumStock = 5, IsLowStock = false, CostPrice = 95_000m, StockValue = 1_900_000m,
                UpdatedAt = new DateTime(2026, 12, 11, 2, 0, 0, DateTimeKind.Utc)
            }
        ],
        Movements =
        [
            new()
            {
                Id = 101, CreatedAt = new DateTime(2026, 12, 10, 1, 15, 0, DateTimeKind.Utc),
                ProductId = 1, Sku = "DRK-001", ProductName = "Nước suối đóng chai 500ml",
                Type = "IMPORT", ReferenceType = "IMPORT", ReferenceId = 1,
                Quantity = 50, QuantityBefore = 0, QuantityAfter = 50, CreatedBy = 1, CreatedByName = "Nguyễn Văn Hưng"
            },
            new()
            {
                Id = 102, CreatedAt = new DateTime(2026, 12, 11, 3, 20, 0, DateTimeKind.Utc),
                ProductId = 1, Sku = "DRK-001", ProductName = "Nước suối đóng chai 500ml",
                Type = "EXPORT", ReferenceType = "EXPORT", ReferenceId = 10,
                Quantity = -5, QuantityBefore = 50, QuantityAfter = 45, CreatedBy = 2, CreatedByName = "Trần Thị Minh"
            }
        ]
    };

    internal static CheckAuditLogStore CreateSampleAuditStore() => new()
    {
        Users =
        [
            new(1, "Nguyễn Văn Hưng", "admin", "ADMIN", "ACTIVE"),
            new(2, "Trần Thị Minh", "manager", "MANAGER", "ACTIVE")
        ],
        Logs =
        [
            new()
            {
                Id = 501, UserId = 1, Action = "APPROVE", Module = "IMPORT", ReferenceId = 1,
                Metadata = "{\"code\":\"PN-2026-001\"}",
                CreatedAt = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Unspecified)
            },
            new()
            {
                Id = 502, UserId = 2, Action = "LOGIN", Module = "AUTH", ReferenceId = null,
                Metadata = null,
                CreatedAt = new DateTime(2026, 12, 11, 8, 30, 0, DateTimeKind.Unspecified)
            }
        ],
        References = new()
        {
            [("IMPORT", 1)] = new("Phiếu nhập PN-2026-001 (#1)", "/ImportOrder/StatusHistory/1")
        }
    };

    private static void SeedOrderEntities(WarehouseDbContext db)
    {
        var user = new User { Id = 1, Username = "admin", FullName = "Nguyễn Văn Hưng", Email = "admin@test", PasswordHash = "x", Role = "ADMIN", Status = "ACTIVE" };
        var supplier = new Supplier { Id = 10, Name = "Nhà cung cấp Đà Nẵng", Status = "ACTIVE" };
        var product1 = new Product { Id = 1, Sku = "DRK-001", Name = "Nước suối đóng chai 500ml", Status = "ACTIVE", HasExpiry = true };
        var product2 = new Product { Id = 2, Sku = "DRY-002", Name = "Mì gói đặc biệt", Status = "ACTIVE", HasExpiry = false };

        var importApproved = new ImportOrder
        {
            Id = 1, Code = "PN-2026-001", SupplierId = 10, ImportDate = new DateOnly(2026, 12, 10),
            Status = "APPROVED", CreatedBy = 1, CreatedAt = new DateTime(2026, 12, 10, 9, 0, 0)
        };
        var importDraft = new ImportOrder
        {
            Id = 2, Code = "PN-2026-002", SupplierId = 10, ImportDate = new DateOnly(2026, 12, 11),
            Status = "DRAFT", CreatedBy = 1, CreatedAt = new DateTime(2026, 12, 11, 9, 0, 0)
        };
        var exportDelivery = new ExportOrder
        {
            Id = 10, Code = "PX-2026-001", Type = "DELIVERY", Destination = "Chi nhánh Hà Nội",
            ExportDate = new DateOnly(2026, 12, 11), Status = "APPROVED", CreatedBy = 1, CreatedAt = new DateTime(2026, 12, 11, 10, 0, 0)
        };
        var exportExpired = new ExportOrder
        {
            Id = 11, Code = "PH-2026-001", Type = "EXPIRED", Reason = "Hết hạn sử dụng lô cũ",
            ExportDate = new DateOnly(2026, 12, 11), Status = "APPROVED", CreatedBy = 1, CreatedAt = new DateTime(2026, 12, 11, 11, 0, 0)
        };

        db.Users.Add(user);
        db.Suppliers.Add(supplier);
        db.Products.AddRange(product1, product2);
        db.ImportOrders.AddRange(importApproved, importDraft);
        db.ImportOrderDetails.AddRange(
            new ImportOrderDetail
            {
                Id = 100, ImportOrderId = 1, ProductId = 1, Quantity = 100, UnitPrice = 12_000m,
                ManufacturingDate = new DateOnly(2026, 10, 1), ExpiryDate = new DateOnly(2027, 10, 1)
            },
            new ImportOrderDetail
            {
                Id = 101, ImportOrderId = 2, ProductId = 2, Quantity = 20, UnitPrice = 10_000m
            });
        db.ExportOrders.AddRange(exportDelivery, exportExpired);
        db.ExportOrderDetails.AddRange(
            new ExportOrderDetail { Id = 200, ExportOrderId = 10, ProductId = 1, Quantity = 40, UnitPrice = 17_500m },
            new ExportOrderDetail { Id = 201, ExportOrderId = 11, ProductId = 2, Quantity = 5, UnitPrice = 15_000m });
        db.SaveChanges();
    }

    private static ClaimsPrincipal MakeUser(int id, string fullName, string role) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, id.ToString()),
        new Claim(ClaimTypes.Name, fullName),
        new Claim(ClaimTypes.Role, role)
    ], "MvcCookie"));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
