using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal static class InventoryChecks
{
    public static async Task RunAsync()
    {
        await CheckCurrentStockAndFilteringAsync();
        await CheckCategoryAggregationAsync();
        await CheckUnapprovedOrdersDoNotReduceStockAsync();
        CheckEfCoreSqlTranslation();
        await CheckControllerModelBuildingAsync();
        Console.WriteLine("PASS: Current inventory and category summary checks (BL32-02)");
    }

    internal static List<VInventoryStatus> SampleRows() =>
    [
        new()
        {
            ProductId = 1, Sku = "DRK-001", Barcode = "893000100001", ProductName = "Nước suối 500ml",
            CategoryId = 10, CategoryName = "Đồ uống", UnitName = "Chai", ProductStatus = "ACTIVE",
            Quantity = 25, MinimumStock = 10, IsLowStock = false, CostPrice = 4000m, StockValue = 100000m,
            UpdatedAt = new DateTime(2026, 6, 1, 8, 0, 0)
        },
        new()
        {
            ProductId = 2, Sku = "DRK-002", Barcode = "893000100002", ProductName = "Trà xanh không đường",
            CategoryId = 10, CategoryName = "Đồ uống", UnitName = "Chai", ProductStatus = "ACTIVE",
            Quantity = 0, MinimumStock = 5, IsLowStock = true, CostPrice = 7000m, StockValue = 0m,
            UpdatedAt = new DateTime(2026, 6, 1, 9, 0, 0)
        },
        new()
        {
            ProductId = 3, Sku = "DRY-001", Barcode = null, ProductName = "Mì gói hộp",
            CategoryId = 20, CategoryName = "Thực phẩm khô", UnitName = "Thùng", ProductStatus = "ACTIVE",
            Quantity = 12, MinimumStock = 5, IsLowStock = false, CostPrice = 95000m, StockValue = null,
            UpdatedAt = new DateTime(2026, 6, 2, 10, 0, 0)
        },
        new()
        {
            ProductId = 4, Sku = "DRY-OLD", Barcode = "893000200009", ProductName = "Bánh quy cũ",
            CategoryId = 20, CategoryName = "Thực phẩm khô", UnitName = "Hộp", ProductStatus = "INACTIVE",
            Quantity = 3, MinimumStock = 2, IsLowStock = false, CostPrice = 30000m, StockValue = 90000m,
            UpdatedAt = new DateTime(2026, 6, 2, 11, 0, 0)
        }
    ];

    private static async Task CheckCurrentStockAndFilteringAsync()
    {
        var store = new CheckInventoryStore { Rows = SampleRows() };
        var service = new InventoryService(store);

        // Unfiltered returns all products including zero-stock, no-expiry, and discontinued products with stock
        var all = await service.GetInventoryAsync();
        Require(all.Items.Count == 4 && all.Items.Select(i => i.ProductId).Distinct().Count() == 4,
            "Unfiltered inventory must return one row per product including zero-stock and inactive items.");
        Require(!all.Filter.HasActiveFilters, "Empty filter should not report HasActiveFilters.");

        // Single product lookup (FR9.1 / BL34)
        var byProduct = await service.GetInventoryAsync(new InventoryFilterRequest { ProductId = 1 });
        Require(byProduct.Items.Count == 1 && byProduct.Items[0].ProductId == 1 && byProduct.Items[0].Quantity == 25,
            "ProductId filter did not return exact Inventory.quantity.");
        Require(byProduct.CategorySummaries.Count == 1 && byProduct.CategorySummaries[0].TotalQuantity == 25 &&
            byProduct.CategorySummaries[0].ProductCount == 1,
            "Category summary did not match filtered product.");

        var directStock = await service.GetProductStockAsync(2);
        Require(directStock is not null && directStock.Quantity == 0,
            "GetProductStockAsync did not return zero-quantity product.");
        Require(await service.GetProductStockAsync(0) is null && await service.GetProductStockAsync(-3) is null &&
            await service.GetProductStockAsync(999) is null,
            "GetProductStockAsync must return null for non-positive or missing product IDs.");

        // Filter by category (FR8.3 / BL32)
        var byCategory = await service.GetInventoryAsync(new InventoryFilterRequest { CategoryId = 20 });
        Require(byCategory.Items.Select(i => i.ProductId).SequenceEqual([4, 3]),
            $"CategoryId filter mismatch or unexpected ordering: [{string.Join(",", byCategory.Items.Select(i => i.ProductId))}].");

        // Keyword lookup by SKU, barcode, product name, and category name (case-insensitive, trimmed)
        var bySku = await service.GetInventoryAsync(new InventoryFilterRequest { Keyword = "  drk-002 " });
        Require(bySku.Items.Select(i => i.ProductId).SequenceEqual([2]), "SKU keyword search failed.");

        var byBarcode = await service.GetInventoryAsync(new InventoryFilterRequest { Keyword = "893000200009" });
        Require(byBarcode.Items.Select(i => i.ProductId).SequenceEqual([4]), "Barcode keyword search failed.");

        var byName = await service.GetInventoryAsync(new InventoryFilterRequest { Keyword = "mì gói" });
        Require(byName.Items.Select(i => i.ProductId).SequenceEqual([3]), "Product name keyword search failed.");

        var byCategoryName = await service.GetInventoryAsync(new InventoryFilterRequest { Keyword = "đồ uống" });
        Require(byCategoryName.Items.Select(i => i.ProductId).SequenceEqual([1, 2]), "Category name keyword search failed.");

        // Combined mismatched ProductId + CategoryId returns empty cleanly
        var mismatched = await service.GetInventoryAsync(new InventoryFilterRequest { ProductId = 1, CategoryId = 20 });
        Require(mismatched.Items.Count == 0 && mismatched.CategorySummaries.Count == 0,
            "Mismatched ProductId + CategoryId should return empty results.");

        // Non-positive IDs and blank keyword normalize to null and do not drop valid rows
        var normalized = await service.GetInventoryAsync(new InventoryFilterRequest { ProductId = 0, CategoryId = -5, Keyword = "   " });
        Require(normalized.Items.Count == 4 && normalized.Filter.ProductId is null &&
            normalized.Filter.CategoryId is null && normalized.Filter.Keyword is null,
            "Non-positive IDs or blank keyword dropped valid inventory rows.");
    }

    private static async Task CheckCategoryAggregationAsync()
    {
        var store = new CheckInventoryStore { Rows = SampleRows() };
        var service = new InventoryService(store);

        var allSummaries = await service.GetCategorySummariesAsync();
        Require(allSummaries.Count == 2, $"Expected 2 category summaries, got {allSummaries.Count}.");

        var drink = allSummaries.Single(s => s.CategoryId == 10);
        Require(drink.CategoryName == "Đồ uống" && drink.ProductCount == 2 &&
            drink.TotalQuantity == 25 && drink.TotalStockValue == 100000m,
            "Drink category summary mismatch.");

        var dryFood = allSummaries.Single(s => s.CategoryId == 20);
        // Product 3 has StockValue == null -> fallback 12 * 95000 = 1,140,000; Product 4 has 90,000 -> total 1,230,000
        Require(dryFood.CategoryName == "Thực phẩm khô" && dryFood.ProductCount == 2 &&
            dryFood.TotalQuantity == 15 && dryFood.TotalStockValue == 1230000m,
            $"Dry food category summary mismatch: qty={dryFood.TotalQuantity}, val={dryFood.TotalStockValue}.");

        var singleCategory = await service.GetCategorySummariesAsync(20);
        Require(singleCategory.Count == 1 && singleCategory[0].TotalQuantity == 15,
            "Single category summary lookup failed.");

        var missingCategory = await service.GetCategorySummariesAsync(999);
        Require(missingCategory.Count == 0, "Missing category should return empty summary list.");
    }

    private static async Task CheckUnapprovedOrdersDoNotReduceStockAsync()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new WarehouseDbContext(options);

        var category = new Category { Id = 1, Name = "Đồ uống", Status = "ACTIVE" };
        var unit = new Unit { Id = 1, Name = "Thùng", Status = "ACTIVE" };
        var product = new Product
        {
            Id = 50, Sku = "SP-50", Name = "Sữa tươi", CategoryId = 1, UnitId = 1,
            CostPrice = 200000m, ExportPrice = 240000m, MinimumStock = 5, HasExpiry = false, Status = "ACTIVE"
        };
        db.Categories.Add(category);
        db.Units.Add(unit);
        db.Products.Add(product);
        db.Inventories.Add(new Inventory { ProductId = 50, Quantity = 15, UpdatedAt = DateTime.UtcNow });

        // Unapproved export orders (DRAFT, PENDING, REJECTED) and unapproved import orders (DRAFT, PENDING)
        db.ExportOrders.AddRange(
            new ExportOrder
            {
                Id = 1, Code = "PX-DRAFT", Type = "DELIVERY", Destination = "CN1",
                ExportDate = new DateOnly(2026, 6, 1), CreatedBy = 1, Status = OrderStatus.Draft,
                ExportOrderDetails = [new ExportOrderDetail { Id = 1, ProductId = 50, Quantity = 6, UnitPrice = 240000m }]
            },
            new ExportOrder
            {
                Id = 2, Code = "PX-PEND", Type = "DELIVERY", Destination = "CN2",
                ExportDate = new DateOnly(2026, 6, 1), CreatedBy = 1, Status = OrderStatus.Pending,
                ExportOrderDetails = [new ExportOrderDetail { Id = 2, ProductId = 50, Quantity = 5, UnitPrice = 240000m }]
            },
            new ExportOrder
            {
                Id = 3, Code = "PX-REJ", Type = "DAMAGE", Reason = "Test",
                ExportDate = new DateOnly(2026, 6, 1), CreatedBy = 1, Status = OrderStatus.Rejected,
                ExportOrderDetails = [new ExportOrderDetail { Id = 3, ProductId = 50, Quantity = 4, UnitPrice = 240000m }]
            });
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 1, Code = "PN-PEND", SupplierId = 1, ImportDate = new DateOnly(2026, 6, 1),
            CreatedBy = 1, Status = OrderStatus.Pending,
            ImportOrderDetails = [new ImportOrderDetail { Id = 1, ProductId = 50, Quantity = 20, UnitPrice = 200000m }]
        });
        await db.SaveChangesAsync();

        // Project Inventory directly (same join as dbo.v_inventory_status) and verify unapproved orders have zero effect
        var rows = await (
            from p in db.Products.AsNoTracking()
            join i in db.Inventories.AsNoTracking() on p.Id equals i.ProductId
            join c in db.Categories.AsNoTracking() on p.CategoryId equals c.Id
            join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
            select new VInventoryStatus
            {
                ProductId = p.Id,
                Sku = p.Sku,
                Barcode = p.Barcode,
                ProductName = p.Name,
                CategoryId = c.Id,
                CategoryName = c.Name,
                UnitName = u.Name,
                ProductStatus = p.Status,
                Quantity = i.Quantity,
                MinimumStock = p.MinimumStock,
                IsLowStock = i.Quantity <= p.MinimumStock,
                CostPrice = p.CostPrice,
                StockValue = i.Quantity * p.CostPrice,
                UpdatedAt = i.UpdatedAt
            }).ToListAsync();

        var service = new InventoryService(new CheckInventoryStore { Rows = rows });
        var snapshot = await service.GetInventoryAsync(new InventoryFilterRequest { ProductId = 50 });
        Require(snapshot.Items.Count == 1 && snapshot.Items[0].Quantity == 15,
            "Unapproved import/export orders altered reported Inventory.quantity.");
        Require(snapshot.CategorySummaries.Count == 1 && snapshot.CategorySummaries[0].TotalQuantity == 15,
            "Category summary was altered by unapproved orders.");
    }

    private static void CheckEfCoreSqlTranslation()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlServer("Server=127.0.0.1;Database=WarehouseManagementChecks;Integrated Security=true;TrustServerCertificate=true;")
            .Options;
        using var db = new WarehouseDbContext(options);

        var sql = InventoryService.ApplyFilter(db.VInventoryStatuses.AsNoTracking(), new InventoryFilterRequest
        {
            ProductId = 5,
            CategoryId = 2,
            Keyword = "SKU"
        }).OrderBy(i => i.CategoryName).ThenBy(i => i.ProductName).ThenBy(i => i.ProductId).ToQueryString();

        Require(sql.Contains("v_inventory_status", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("product_id", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("category_id", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("sku", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("barcode", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("product_name", StringComparison.OrdinalIgnoreCase) &&
            sql.Contains("category_name", StringComparison.OrdinalIgnoreCase),
            "EF Core inventory filter SQL translation is missing expected view or columns.");
    }

    private static async Task CheckControllerModelBuildingAsync()
    {
        var expiryStore = new CheckExpiryStore
        {
            Rows = [new VExpiryAlert { ProductId = 1, ImportDetailId = 10, Sku = "DRK-001", ProductName = "Nước suối 500ml", ImportCode = "PN-1", DaysToExpiry = 5, CurrentStock = 25 }]
        };
        var inventoryStore = new CheckInventoryStore
        {
            Rows = SampleRows(),
            Categories =
            [
                new Category { Id = 10, Name = "Đồ uống", Status = "ACTIVE" },
                new Category { Id = 20, Name = "Thực phẩm khô", Status = "ACTIVE" }
            ],
            Products =
            [
                new Product { Id = 1, Sku = "DRK-001", Name = "Nước suối 500ml", Status = "ACTIVE" },
                new Product { Id = 3, Sku = "DRY-001", Name = "Mì gói hộp", Status = "ACTIVE" }
            ]
        };

        var controller = new InventoryController(new ExpiryAlertService(expiryStore), new InventoryService(inventoryStore))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        // Valid filter populates items, category summaries, dropdowns, and keeps expiry alerts intact
        var validResult = await controller.Index("urgent", new InventoryFilterRequest { CategoryId = 20 });
        var validModel = (validResult as ViewResult)?.Model as InventoryPageViewModel;
        Require(validModel is not null &&
            validModel.Filter == "urgent" &&
            validModel.Alerts.Count == 1 &&
            validModel.InventoryFilter.CategoryId == 20 &&
            validModel.InventoryFilterError is null &&
            validModel.Items.Count == 2 &&
            validModel.TotalQuantity == 15 &&
            validModel.CategorySummaries.Count == 1 &&
            validModel.CategorySummaries[0].TotalQuantity == 15 &&
            validModel.FilterCategories.Count == 2 &&
            validModel.FilterProducts.Count == 2,
            "InventoryController.Index did not assemble complete InventoryPageViewModel.");

        // Invalid filter binding clears inventory list, sets InventoryFilterError, preserves dropdowns and alerts
        controller.ModelState.AddModelError(nameof(InventoryFilterRequest.ProductId), "Invalid integer.");
        var invalidResult = await controller.Index("all", new InventoryFilterRequest());
        var invalidModel = (invalidResult as ViewResult)?.Model as InventoryPageViewModel;
        Require(invalidModel is not null &&
            invalidModel.InventoryFilterError == InventoryService.InvalidFilterMessage &&
            invalidModel.Items.Count == 0 &&
            invalidModel.CategorySummaries.Count == 0 &&
            invalidModel.FilterCategories.Count == 2 &&
            invalidModel.Alerts.Count == 1,
            "InventoryController.Index did not handle invalid filter binding cleanly.");

        // Movements JSON endpoint: returns product & movements, validates invalid/missing productId
        controller.ModelState.Clear();
        inventoryStore.Movements =
        [
            new VStockMovementHistory
            {
                Id = 10, ProductId = 1, Type = "IMPORT", ReferenceType = "IMPORT_ORDER", ReferenceId = 5,
                Quantity = 25, QuantityBefore = 0, QuantityAfter = 25, CreatedAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc),
                CreatedByName = "Admin"
            }
        ];
        var badMovementResult = await controller.Movements(0);
        Require(badMovementResult is BadRequestObjectResult, "InventoryController.Movements should return 400 for non-positive productId.");

        var missingMovementResult = await controller.Movements(999);
        Require(missingMovementResult is NotFoundObjectResult, "InventoryController.Movements should return 404 for unknown product.");

        var okMovementResult = await controller.Movements(1) as JsonResult;
        Require(okMovementResult?.Value is not null, "InventoryController.Movements did not return JSON for a valid product.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
