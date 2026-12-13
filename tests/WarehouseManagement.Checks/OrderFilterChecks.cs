using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal static class OrderFilterChecks
{
    public static async Task RunAsync()
    {
        CheckImportOrderFiltering();
        CheckExportOrderFiltering();
        await CheckOrderServiceGuardsAsync();
        await CheckDeliveryDestinationsInMemoryAsync();
        CheckEfCoreSqlTranslation();
        await CheckControllerInvalidFilterHandlingAsync();
        Console.WriteLine("PASS: Order and export history filtering checks (BL31-02)");
    }

    private static void CheckImportOrderFiltering()
    {
        var imports = new List<VImportOrderTotal>
        {
            new() { Id = 1, Code = "PN-001", ImportDate = new DateOnly(2026, 5, 1), Status = "APPROVED", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 2, Code = "PN-002", ImportDate = new DateOnly(2026, 5, 10), Status = "APPROVED", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 3, Code = "PN-003", ImportDate = new DateOnly(2026, 5, 31), Status = "APPROVED", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 4, Code = "PN-004", ImportDate = new DateOnly(2026, 4, 30), Status = "APPROVED", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 5, Code = "PN-005", ImportDate = new DateOnly(2026, 6, 1), Status = "APPROVED", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 6, Code = "PN-006", ImportDate = new DateOnly(2026, 5, 10), Status = "DRAFT", SupplierId = 10, SupplierName = "NCC Minh Anh" },
            new() { Id = 7, Code = "PN-007", ImportDate = new DateOnly(2026, 5, 10), Status = "APPROVED", SupplierId = 20, SupplierName = "NCC Toàn Phát" }
        };

        // Combined conditions + inclusive start/end date boundaries + inapplicable destination/type ignored
        var filter = new ImportOrderFilterRequest
        {
            Status = " approved ",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            SupplierId = 10,
            Type = "DELIVERY",
            Destination = "Chi nhánh không tồn tại"
        };
        var (normalized, error) = OrderFilterPolicy.NormalizeImportFilter(filter);
        Require(error is null, "Valid import date range produced an error.");
        Require(normalized.Status == "APPROVED" && normalized.SupplierId == 10 &&
            normalized.Type is null && normalized.Destination is null,
            "Import filter normalization did not strip inapplicable fields.");

        var matched = OrderFilterPolicy.ApplyImportFilter(imports.AsQueryable(), filter).Select(o => o.Id).ToList();
        Require(matched.SequenceEqual([1, 2, 3]),
            $"Import filter did not match inclusive start/end dates and combined conditions: [{string.Join(",", matched)}].");

        // Single-day range
        var singleDay = OrderFilterPolicy.ApplyImportFilter(imports.AsQueryable(), new ImportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 10),
            ToDate = new DateOnly(2026, 5, 10)
        }).Select(o => o.Id).ToList();
        Require(singleDay.SequenceEqual([2, 6, 7]), "Import single-day range failed.");

        // Non-positive supplierId and invalid status must not drop valid orders
        var lenient = OrderFilterPolicy.ApplyImportFilter(imports.AsQueryable(), new ImportOrderFilterRequest
        {
            Status = "UNKNOWN",
            SupplierId = 0,
            Destination = "Ignored"
        }).Select(o => o.Id).ToList();
        Require(lenient.Count == imports.Count, "Inapplicable or empty import filters dropped valid orders.");

        // Keyword search (case-insensitive)
        var byKeyword = OrderFilterPolicy.ApplyImportFilter(imports.AsQueryable(), new ImportOrderFilterRequest
        {
            Keyword = "toàn phát"
        }).Select(o => o.Id).ToList();
        Require(byKeyword.SequenceEqual([7]), "Import keyword search failed.");

        // Invalid date range
        var (_, rangeError) = OrderFilterPolicy.NormalizeImportFilter(new ImportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 6, 2),
            ToDate = new DateOnly(2026, 6, 1)
        });
        Require(rangeError == OrderFilterPolicy.InvalidDateRangeMessage, "Inverted import date range was accepted.");
    }

    private static void CheckExportOrderFiltering()
    {
        var exports = new List<VExportOrderTotal>
        {
            new() { Id = 1, Code = "PX-001", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 5, 1), Status = "APPROVED" },
            new() { Id = 2, Code = "PX-002", Type = "DELIVERY", Destination = "Chi nhánh Q1 - HCM", ExportDate = new DateOnly(2026, 5, 15), Status = "APPROVED" },
            new() { Id = 3, Code = "PX-003", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 5, 31), Status = "APPROVED" },
            new() { Id = 4, Code = "PX-004", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 4, 30), Status = "APPROVED" },
            new() { Id = 5, Code = "PX-005", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 6, 1), Status = "APPROVED" },
            new() { Id = 6, Code = "PX-006", Type = "DELIVERY", Destination = "Chi nhánh Q7", ExportDate = new DateOnly(2026, 5, 15), Status = "APPROVED" },
            new() { Id = 7, Code = "PX-007", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 5, 15), Status = "PENDING" },
            new() { Id = 8, Code = "PH-001", Type = "DAMAGE", Destination = null, ExportDate = new DateOnly(2026, 5, 1), Status = "APPROVED" },
            new() { Id = 9, Code = "PH-002", Type = "EXPIRED", Destination = null, ExportDate = new DateOnly(2026, 5, 31), Status = "APPROVED" },
            new() { Id = 10, Code = "PH-003", Type = "DAMAGE", Destination = null, ExportDate = new DateOnly(2026, 5, 15), Status = "DRAFT" }
        };

        // Delivery screen: status + destination + inclusive boundaries; inapplicable supplierId & DAMAGE type ignored
        var deliveryFilter = new ExportOrderFilterRequest
        {
            Type = "DAMAGE",
            Status = "APPROVED",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            Destination = " chi nhánh q1 ",
            SupplierId = 99
        };
        var (normalizedDelivery, deliveryError) = OrderFilterPolicy.NormalizeExportFilter(deliveryFilter, ExportOrderFilterScope.DeliveryOnly);
        Require(deliveryError is null && normalizedDelivery.SupplierId is null && normalizedDelivery.Type == string.Empty &&
            normalizedDelivery.Destination == "chi nhánh q1", "Delivery filter normalization failed.");

        var deliveryMatched = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), deliveryFilter, ExportOrderFilterScope.DeliveryOnly)
            .Select(o => o.Id).ToList();
        Require(deliveryMatched.SequenceEqual([1, 2, 3]),
            $"Delivery export filter mismatch: [{string.Join(",", deliveryMatched)}].");

        // Damaged screen: inapplicable destination, supplierId, and DELIVERY type must NOT drop valid DAMAGE/EXPIRED orders
        var damagedAllFilter = new ExportOrderFilterRequest
        {
            Type = "DELIVERY",
            Status = "APPROVED",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            Destination = "Chi nhánh Q1",
            SupplierId = 12
        };
        var (normalizedDamaged, damagedError) = OrderFilterPolicy.NormalizeExportFilter(damagedAllFilter, ExportOrderFilterScope.DamagedOnly);
        Require(damagedError is null && normalizedDamaged.Destination is null && normalizedDamaged.SupplierId is null &&
            normalizedDamaged.Type == string.Empty, "Damaged filter should clear inapplicable destination/supplier/DELIVERY type.");

        var damagedAllMatched = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), damagedAllFilter, ExportOrderFilterScope.DamagedOnly)
            .Select(o => o.Id).ToList();
        Require(damagedAllMatched.SequenceEqual([8, 9]),
            $"Damaged combined filter dropped valid orders or leaked DELIVERY: [{string.Join(",", damagedAllMatched)}].");

        // Damaged screen filtered by specific type EXPIRED
        var expiredOnly = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), new ExportOrderFilterRequest
        {
            Type = "expired",
            Destination = "Ignored"
        }, ExportOrderFilterScope.DamagedOnly).Select(o => o.Id).ToList();
        Require(expiredOnly.SequenceEqual([9]), "Damaged EXPIRED type filter failed.");

        // AllExports history: all types without destination returns DELIVERY + DAMAGE + EXPIRED
        var allMayApproved = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), new ExportOrderFilterRequest
        {
            Status = "APPROVED",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31)
        }, ExportOrderFilterScope.AllExports).Select(o => o.Id).ToList();
        Require(allMayApproved.SequenceEqual([1, 2, 3, 6, 8, 9]),
            $"AllExports history filter mismatch: [{string.Join(",", allMayApproved)}].");

        // AllExports history: DAMAGE + destination ignores destination so DAMAGE orders are not lost
        var allDamageWithDest = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), new ExportOrderFilterRequest
        {
            Type = "DAMAGE",
            Destination = "Chi nhánh Q1"
        }, ExportOrderFilterScope.AllExports).Select(o => o.Id).ToList();
        Require(allDamageWithDest.SequenceEqual([8, 10]),
            "AllExports DAMAGE filter lost valid orders when inapplicable destination was supplied.");

        // AllExports history: empty type + destination filters DELIVERY orders matching destination
        var allByDest = OrderFilterPolicy.ApplyExportFilter(exports.AsQueryable(), new ExportOrderFilterRequest
        {
            Destination = "Q7"
        }, ExportOrderFilterScope.AllExports).Select(o => o.Id).ToList();
        Require(allByDest.SequenceEqual([6]), "AllExports destination filter failed.");
    }

    private static async Task CheckOrderServiceGuardsAsync()
    {
        var service = new OrderService(null!);
        ClaimsPrincipal MakeUser(string role) => new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "5"),
            new Claim(ClaimTypes.Role, role)
        }, "test"));

        // Invalid date range returns error without touching repository
        var (impOrders, impFilter, impErr) = await service.FilterImportOrdersAsync(new ImportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 20),
            ToDate = new DateOnly(2026, 5, 10),
            Status = "approved",
            SupplierId = 3
        });
        Require(impOrders.Count == 0 && impErr == OrderFilterPolicy.InvalidDateRangeMessage &&
            impFilter.Status == "APPROVED" && impFilter.SupplierId == 3,
            "FilterImportOrdersAsync did not reject invalid date range cleanly.");

        var (expOrders, expFilter, expErr) = await service.FilterExportOrdersAsync(false, new ExportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 20),
            ToDate = new DateOnly(2026, 5, 10),
            Destination = "  Kho Q1 "
        });
        Require(expOrders.Count == 0 && expErr == OrderFilterPolicy.InvalidDateRangeMessage &&
            expFilter.Destination == "Kho Q1",
            "FilterExportOrdersAsync did not reject invalid date range cleanly.");

        // Export history role enforcement
        var anonHistory = await service.GetExportHistoryAsync(new ExportOrderFilterRequest(), new ClaimsPrincipal());
        Require(anonHistory.Result == ExportHistoryResult.Forbidden, "Anonymous user was allowed to query export history.");

        var empDamage = await service.GetExportHistoryAsync(new ExportOrderFilterRequest { Type = "DAMAGE" }, MakeUser("EMPLOYEE"));
        var empExpired = await service.GetExportHistoryAsync(new ExportOrderFilterRequest { Type = "expired" }, MakeUser("EMPLOYEE"));
        Require(empDamage.Result == ExportHistoryResult.Forbidden && empExpired.Result == ExportHistoryResult.Forbidden,
            "Employee was allowed to query DAMAGE/EXPIRED export history.");

        var mgrInvalidRange = await service.GetExportHistoryAsync(new ExportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 10),
            ToDate = new DateOnly(2026, 5, 1)
        }, MakeUser("MANAGER"));
        Require(mgrInvalidRange.Result == ExportHistoryResult.InvalidRange &&
            mgrInvalidRange.Error == OrderFilterPolicy.InvalidDateRangeMessage,
            "GetExportHistoryAsync did not return InvalidRange for inverted dates.");
    }

    private static async Task CheckDeliveryDestinationsInMemoryAsync()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new WarehouseDbContext(options);
        db.ExportOrders.AddRange(
            new ExportOrder { Id = 1, Code = "PX-1", Type = "DELIVERY", Destination = "  Chi nhánh Q3  ", ExportDate = new DateOnly(2026, 5, 1), CreatedBy = 1, Status = "APPROVED" },
            new ExportOrder { Id = 2, Code = "PX-2", Type = "DELIVERY", Destination = "Chi nhánh Q1", ExportDate = new DateOnly(2026, 5, 2), CreatedBy = 1, Status = "DRAFT" },
            new ExportOrder { Id = 3, Code = "PX-3", Type = "DELIVERY", Destination = "chi nhánh q3", ExportDate = new DateOnly(2026, 5, 3), CreatedBy = 1, Status = "PENDING" },
            new ExportOrder { Id = 4, Code = "PX-4", Type = "DELIVERY", Destination = "   ", ExportDate = new DateOnly(2026, 5, 4), CreatedBy = 1, Status = "DRAFT" },
            new ExportOrder { Id = 5, Code = "PH-1", Type = "DAMAGE", Destination = "Should Not Appear", Reason = "Broken", ExportDate = new DateOnly(2026, 5, 5), CreatedBy = 1, Status = "APPROVED" },
            new ExportOrder { Id = 6, Code = "PH-2", Type = "EXPIRED", Destination = null, Reason = "Expired", ExportDate = new DateOnly(2026, 5, 6), CreatedBy = 1, Status = "APPROVED" }
        );
        await db.SaveChangesAsync();

        var service = new OrderService(new OrderRepository(db));
        var destinations = await service.GetDeliveryDestinationsAsync();
        Require(destinations.Count == 2 &&
            string.Equals(destinations[0], "Chi nhánh Q1", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(destinations[1], "Chi nhánh Q3", StringComparison.OrdinalIgnoreCase),
            $"Delivery destinations extraction incorrect: [{string.Join(", ", destinations)}].");
    }

    private static void CheckEfCoreSqlTranslation()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlServer("Server=127.0.0.1;Database=WarehouseManagementChecks;Integrated Security=true;TrustServerCertificate=true;")
            .Options;
        using var db = new WarehouseDbContext(options);

        var importSql = OrderFilterPolicy.ApplyImportFilter(db.VImportOrderTotals.AsNoTracking(), new ImportOrderFilterRequest
        {
            Status = "APPROVED",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            SupplierId = 7,
            Keyword = "PN"
        }).OrderByDescending(o => o.Id).ToQueryString();
        Require(importSql.Contains("import_date", StringComparison.OrdinalIgnoreCase) &&
            importSql.Contains("supplier_id", StringComparison.OrdinalIgnoreCase) &&
            importSql.Contains("status", StringComparison.OrdinalIgnoreCase),
            "EF Core import filter SQL translation is missing expected columns.");

        var deliverySql = OrderFilterPolicy.ApplyExportFilter(db.VExportOrderTotals.AsNoTracking(), new ExportOrderFilterRequest
        {
            Status = "APPROVED",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            Destination = "Q1",
            Keyword = "PX"
        }, ExportOrderFilterScope.DeliveryOnly).OrderByDescending(o => o.Id).ToQueryString();
        Require(deliverySql.Contains("export_date", StringComparison.OrdinalIgnoreCase) &&
            deliverySql.Contains("destination", StringComparison.OrdinalIgnoreCase) &&
            deliverySql.Contains("type", StringComparison.OrdinalIgnoreCase),
            "EF Core delivery export filter SQL translation is missing expected columns.");

        var damagedSql = OrderFilterPolicy.ApplyExportFilter(db.VExportOrderTotals.AsNoTracking(), new ExportOrderFilterRequest
        {
            Type = "EXPIRED",
            Status = "PENDING",
            FromDate = new DateOnly(2026, 5, 1),
            ToDate = new DateOnly(2026, 5, 31),
            Destination = "ShouldBeIgnored"
        }, ExportOrderFilterScope.DamagedOnly).OrderByDescending(o => o.Id).ToQueryString();
        Require(damagedSql.Contains("export_date", StringComparison.OrdinalIgnoreCase) &&
            !damagedSql.Contains("ShouldBeIgnored", StringComparison.OrdinalIgnoreCase),
            "EF Core damaged export filter SQL unexpectedly included inapplicable destination.");
    }

    private static async Task CheckControllerInvalidFilterHandlingAsync()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new WarehouseDbContext(options);
        db.ExportOrders.Add(new ExportOrder
        {
            Id = 1,
            Code = "PX-CTRL-1",
            Type = "DELIVERY",
            Destination = "Chi nhánh Trung tâm",
            ExportDate = new DateOnly(2026, 5, 5),
            CreatedBy = 1,
            Status = "APPROVED"
        });
        await db.SaveChangesAsync();

        var orderService = new OrderService(new OrderRepository(db));
        var supplierService = new SupplierService(new FakeSupplierStore([
            new Supplier { Id = 1, Name = "NCC Active", Status = "ACTIVE" },
            new Supplier { Id = 2, Name = "NCC Inactive", Status = "INACTIVE" }
        ]));
        var productService = new ProductService(new FakeProductStore());

        var importController = new ImportOrderController(orderService, supplierService, productService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        importController.ModelState.AddModelError("FromDate", "Invalid date.");
        var importInvalidResult = await importController.Index(new ImportOrderFilterRequest { SupplierId = 2 });
        var importModel = (importInvalidResult as ViewResult)?.Model as ImportOrderPageViewModel;
        Require(importModel is not null &&
            importModel.Orders.Count == 0 &&
            !string.IsNullOrEmpty(importModel.FilterError) &&
            importModel.ActiveSuppliers.Count == 1 &&
            importModel.FilterSuppliers.Count == 2,
            "ImportOrderController did not handle invalid filter binding or expose all FilterSuppliers.");

        var exportController = new ExportOrderController(orderService, productService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var exportRangeResult = await exportController.Index(new ExportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 20),
            ToDate = new DateOnly(2026, 5, 1),
            Destination = "Chi nhánh Trung tâm"
        });
        var exportModel = (exportRangeResult as ViewResult)?.Model as ExportOrderPageViewModel;
        Require(exportModel is not null &&
            exportModel.Orders.Count == 0 &&
            exportModel.FilterError == OrderFilterPolicy.InvalidDateRangeMessage &&
            exportModel.AvailableDestinations.SequenceEqual(["Chi nhánh Trung tâm"]),
            "ExportOrderController did not return AvailableDestinations or FilterError cleanly.");

        var damagedRangeResult = await exportController.Damaged(new ExportOrderFilterRequest
        {
            FromDate = new DateOnly(2026, 5, 20),
            ToDate = new DateOnly(2026, 5, 1),
            Destination = "Ignored"
        });
        var damagedModel = (damagedRangeResult as ViewResult)?.Model as ExportOrderPageViewModel;
        Require(damagedModel is not null &&
            damagedModel.IsDamaged &&
            damagedModel.Orders.Count == 0 &&
            damagedModel.FilterError == OrderFilterPolicy.InvalidDateRangeMessage &&
            damagedModel.AvailableDestinations.Count == 0 &&
            damagedModel.Filter.Destination is null,
            "ExportOrderController.Damaged did not clear destination or handle invalid date range cleanly.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FakeSupplierStore(List<Supplier> items) : ISupplierStore
    {
        public Task<List<Supplier>> GetAllAsync() => Task.FromResult(items);
        public Task<Supplier?> GetByIdAsync(int id) => Task.FromResult(items.FirstOrDefault(s => s.Id == id));
        public Task<Supplier> CreateAsync(Supplier supplier) => throw new NotImplementedException();
        public Task SaveChangesAsync() => Task.CompletedTask;
    }

    private sealed class FakeProductStore : IProductStore
    {
        public Task<List<Product>> GetAllAsync() => Task.FromResult<List<Product>>([]);
        public Task<List<Product>> GetActiveAsync() => Task.FromResult<List<Product>>([]);
        public Task<Product?> GetByIdAsync(int id) => Task.FromResult<Product?>(null);
        public Task<Product?> GetActiveByIdAsync(int id) => Task.FromResult<Product?>(null);
        public Task<Product?> GetForUpdateAsync(int id) => Task.FromResult<Product?>(null);
        public Task<bool> SkuOrBarcodeExistsAsync(string sku, string? barcode, int? exceptId = null) => Task.FromResult(false);
        public Task<bool> CategoryIsActiveAsync(int categoryId) => Task.FromResult(true);
        public Task<bool> UnitIsActiveAsync(int unitId) => Task.FromResult(true);
        public Task<bool> DeactivateAsync(int id) => Task.FromResult(false);
        public Task<bool> ActivateAsync(int id) => Task.FromResult(false);
        public Task<bool> TryCreateAsync(Product product) => Task.FromResult(false);
        public Task<bool> TrySaveChangesAsync() => Task.FromResult(false);
    }
}
