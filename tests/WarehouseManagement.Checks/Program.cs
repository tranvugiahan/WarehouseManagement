using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.SqlClient;
using WarehouseManagement.Controllers;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

if (Environment.GetEnvironmentVariable("WAREHOUSE_ORDER_ACTION_CHECK") == "1")
{
    await OrderActionChecks.RunAsync();
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_EXPIRY_READONLY_CHECK") == "1")
{
    var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = config.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    await using var db = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>().UseSqlServer(connection)
        .AddInterceptors(new ReadOnlyCheckInterceptor()).Options);
    var expiryOptions = config.GetSection(ExpiryAlertOptions.SectionName).Get<ExpiryAlertOptions>() ?? new ExpiryAlertOptions();
    var warningThresholdDays = expiryOptions.GetEffectiveWarningThresholdDays();
    var rows = await new ExpiryAlertRepository(db).GetAlertsAsync(warningThresholdDays);
    if (rows.Any(row => row.ExpiryDate is null || row.DaysToExpiry is null || row.DaysToExpiry > warningThresholdDays || row.CurrentStock <= 0))
        throw new InvalidOperationException("Expiry repository returned a row outside its expected bounds.");
    var invalid = await (from alert in db.VExpiryAlerts
                         join detail in db.ImportOrderDetails on alert.ImportDetailId equals detail.Id
                         join order in db.ImportOrders on detail.ImportOrderId equals order.Id
                         join inventory in db.Inventories on detail.ProductId equals inventory.ProductId
                         where order.Status != "APPROVED" || inventory.Quantity <= 0 || detail.ExpiryDate == null
                         select alert.ProductId).AnyAsync();
    if (invalid) throw new InvalidOperationException("Expiry view returned an unapproved, undated or out-of-stock row.");
    Console.WriteLine($"PASS: SQL expiry view and repository read successfully; {rows.Count} warning rows. No database writes.");
    return;
}

await NotificationChecks.RunAsync();
await DatabaseBackupChecks.RunAsync();
await ExpiryChecks.RunAsync();
await OrderFilterChecks.RunAsync();
await InventoryChecks.RunAsync();
await StatusHistoryChecks.RunAsync();
await ExportChecks.RunAsync();
await OrderActionChecks.RunAsync();
await StockTakeChecks.RunAsync();

if (Environment.GetEnvironmentVariable("WAREHOUSE_INVENTORY_READONLY_CHECK") == "1")
{
    var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = config.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    await using var db = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>().UseSqlServer(connection)
        .AddInterceptors(new ReadOnlyCheckInterceptor()).Options);

    var repo = new InventoryRepository(db);
    var service = new InventoryService(repo);
    var snapshot = await service.GetInventoryAsync();
    var rawInventories = await db.Inventories.AsNoTracking().ToDictionaryAsync(i => i.ProductId, i => i.Quantity);
    var productCategories = await db.Products.AsNoTracking().Select(p => new { p.Id, p.CategoryId }).ToListAsync();

    if (snapshot.Items.Count != rawInventories.Count)
        throw new InvalidOperationException($"v_inventory_status row count ({snapshot.Items.Count}) did not match inventory table count ({rawInventories.Count}).");

    foreach (var item in snapshot.Items)
    {
        if (!rawInventories.TryGetValue(item.ProductId, out var qty) || qty != item.Quantity)
            throw new InvalidOperationException($"Product {item.ProductId} quantity mismatch between v_inventory_status ({item.Quantity}) and inventory ({qty}).");
    }

    var expectedCategoryTotals = productCategories
        .Where(p => rawInventories.ContainsKey(p.Id))
        .GroupBy(p => p.CategoryId)
        .ToDictionary(g => g.Key, g => g.Sum(p => (long)rawInventories[p.Id]));

    if (snapshot.CategorySummaries.Count != expectedCategoryTotals.Count)
        throw new InvalidOperationException("Category summary count did not match grouped inventory categories.");

    foreach (var summary in snapshot.CategorySummaries)
    {
        if (!expectedCategoryTotals.TryGetValue(summary.CategoryId, out var expectedQty) || expectedQty != summary.TotalQuantity)
            throw new InvalidOperationException($"Category {summary.CategoryId} total mismatch: summary={summary.TotalQuantity}, expected={expectedQty}.");
    }

    if (snapshot.Items.Count > 0)
    {
        var sample = snapshot.Items[0];
        var byProduct = await service.GetProductStockAsync(sample.ProductId);
        if (byProduct is null || byProduct.Quantity != sample.Quantity)
            throw new InvalidOperationException("GetProductStockAsync SQL read mismatch.");

        var byCategory = await service.GetInventoryAsync(new InventoryFilterRequest { CategoryId = sample.CategoryId });
        if (byCategory.Items.Any(i => i.CategoryId != sample.CategoryId) || !byCategory.Items.Any(i => i.ProductId == sample.ProductId))
            throw new InvalidOperationException("SQL CategoryId filter mismatch.");
    }

    Console.WriteLine($"PASS: SQL inventory read-only check succeeded (products={snapshot.Items.Count}, categories={snapshot.CategorySummaries.Count}, totalQty={snapshot.Items.Sum(i => (long)i.Quantity)}). No database writes.");
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_ORDER_FILTER_READONLY_CHECK") == "1")
{
    var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = config.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    await using var db = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>().UseSqlServer(connection)
        .AddInterceptors(new ReadOnlyCheckInterceptor()).Options);
    var repo = new OrderRepository(db);
    var allImports = await repo.GetImportTotalsAsync();
    var allDeliveries = await repo.GetExportTotalsAsync(false);
    var allDamaged = await repo.GetExportTotalsAsync(true);
    var allExports = await repo.GetExportTotalsAsync(ExportOrderFilterScope.AllExports);
    var destinations = await repo.GetDeliveryDestinationsAsync();

    if (allDeliveries.Any(o => o.Type != "DELIVERY"))
        throw new InvalidOperationException("Delivery filter returned non-DELIVERY export order.");
    if (allDamaged.Any(o => o.Type is not ("DAMAGE" or "EXPIRED")))
        throw new InvalidOperationException("Damaged filter returned non-DAMAGE/EXPIRED export order.");
    if (allExports.Count != allDeliveries.Count + allDamaged.Count)
        throw new InvalidOperationException("AllExports count did not equal DELIVERY + DAMAGE/EXPIRED counts.");

    // Verify inapplicable filters do not drop valid rows in SQL Server
    var importsWithInapplicable = await repo.GetImportTotalsAsync(new ImportOrderFilterRequest
    {
        Type = "DELIVERY",
        Destination = "__non_existent_destination__"
    });
    if (importsWithInapplicable.Count != allImports.Count)
        throw new InvalidOperationException("Inapplicable export filters dropped valid SQL import rows.");

    var damagedWithInapplicable = await repo.GetExportTotalsAsync(true, new ExportOrderFilterRequest
    {
        Type = "DELIVERY",
        Destination = "__non_existent_destination__",
        SupplierId = 999999
    });
    if (damagedWithInapplicable.Count != allDamaged.Count)
        throw new InvalidOperationException("Inapplicable delivery/supplier filters dropped valid SQL damaged rows.");

    // Verify boundary date filter and destination filter on live data when rows exist
    if (allImports.Count > 0)
    {
        var sample = allImports[0];
        var exactImport = await repo.GetImportTotalsAsync(new ImportOrderFilterRequest
        {
            Status = sample.Status,
            FromDate = sample.ImportDate,
            ToDate = sample.ImportDate,
            SupplierId = sample.SupplierId
        });
        if (!exactImport.Any(o => o.Id == sample.Id))
            throw new InvalidOperationException("Exact boundary SQL import filter missed the target import order.");
    }

    if (allDeliveries.Count > 0)
    {
        var sample = allDeliveries[0];
        var exactDelivery = await repo.GetExportTotalsAsync(false, new ExportOrderFilterRequest
        {
            Status = sample.Status,
            FromDate = sample.ExportDate,
            ToDate = sample.ExportDate,
            Destination = sample.Destination
        });
        if (!exactDelivery.Any(o => o.Id == sample.Id))
            throw new InvalidOperationException("Exact boundary SQL delivery filter missed the target export order.");
    }

    Console.WriteLine($"PASS: SQL order filter read-only check succeeded (imports={allImports.Count}, deliveries={allDeliveries.Count}, damaged={allDamaged.Count}, destinations={destinations.Count}). No database writes.");
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_SQL_APPROVAL_CHECK") == "1")
{
    var configuration = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = configuration.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    if (Environment.GetEnvironmentVariable("WAREHOUSE_SQL_ALLOW_UNENCRYPTED") == "1")
    {
        var local = new SqlConnectionStringBuilder(connection) { Encrypt = false };
        connection = local.ConnectionString;
    }
    await using var sql = new SqlConnection(connection);
    await sql.OpenAsync();
    await using (var identity = new SqlCommand("SELECT DB_NAME(), @@SERVERNAME", sql))
    await using (var reader = await identity.ExecuteReaderAsync())
    {
        await reader.ReadAsync();
        var databaseName = reader.GetString(0);
        var serverName = reader.GetString(1);
        Console.WriteLine($"Verified SQL target: database={databaseName}, server={serverName}");
        if (!string.Equals(databaseName, "warehouse_db", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing approval check outside warehouse_db.");
    }
    var script = Regex.Replace(File.ReadAllText(Path.GetFullPath("tests/order-approval-sql.check.sql")),
        @"(?m)^\s*:ON ERROR EXIT\s*$", string.Empty);
    await using var command = new SqlCommand(script, sql) { CommandTimeout = 120 };
    await command.ExecuteNonQueryAsync();
    Console.WriteLine("PASS: SQL approval and StockMovement check completed; test rows were rolled back.");
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_SQL_DIAGNOSTIC") == "1")
{
    var configuration = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = configuration.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    var parsed = new SqlConnectionStringBuilder(connection);
    Console.WriteLine($"SQL config: server={parsed.DataSource}, database={parsed.InitialCatalog}, encrypt={parsed.Encrypt}, trustServerCertificate={parsed.TrustServerCertificate}, integratedSecurity={parsed.IntegratedSecurity}, userIdPresent={!string.IsNullOrEmpty(parsed.UserID)}");
    foreach (var encrypt in new[] { true, false })
    {
        var candidate = new SqlConnectionStringBuilder(connection) { Encrypt = encrypt, TrustServerCertificate = true };
        try
        {
            await using var probe = new SqlConnection(candidate.ConnectionString);
            await probe.OpenAsync();
            await using var command = new SqlCommand("SELECT DB_NAME()", probe);
            var databaseName = (string?)await command.ExecuteScalarAsync();
            Console.WriteLine($"Probe encrypt={encrypt}: connected database={databaseName}");
        }
        catch (SqlException ex)
        {
            Console.WriteLine($"Probe encrypt={encrypt}: SqlException number={ex.Number}, class={ex.Class}, state={ex.State}, message={ex.Message.Split(Environment.NewLine)[0]}");
        }
    }
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_STATUS_HISTORY_READONLY_CHECK") == "1")
{
    var configuration = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = configuration.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    await using var sql = new SqlConnection(connection);
    await sql.OpenAsync();
    string[] procedures = ["sp_submit_import_order", "sp_submit_export_order", "sp_approve_import_order",
        "sp_approve_export_order", "sp_reject_order", "sp_reopen_order", "sp_cancel_order"];
    foreach (var procedure in procedures)
    {
        await using var command = new SqlCommand("SELECT OBJECT_DEFINITION(OBJECT_ID(@name))", sql);
        command.Parameters.AddWithValue("@name", "dbo." + procedure);
        var definition = await command.ExecuteScalarAsync() as string;
        if (definition is null || !definition.Contains("sp_log_status", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Missing history logging or definition unavailable: {procedure}.");
        Console.WriteLine($"PASS: {procedure} calls status history logging.");
    }
    await using (var command = new SqlCommand("SELECT OBJECT_DEFINITION(OBJECT_ID('dbo.sp_log_status'))", sql))
    {
        var definition = await command.ExecuteScalarAsync() as string;
        string[] fields = ["document_type", "document_id", "old_status", "new_status", "reason", "changed_by"];
        if (definition is null || !definition.Contains("INSERT INTO dbo.status_history", StringComparison.OrdinalIgnoreCase) ||
            fields.Any(field => !definition.Contains(field, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Status history insert definition is missing required fields or unavailable.");
    }
    await using (var command = new SqlCommand("SELECT OBJECT_DEFINITION(object_id) FROM sys.triggers WHERE parent_id = OBJECT_ID('dbo.status_history') AND name = 'trg_sh_block' AND is_disabled = 0", sql))
    {
        var definition = await command.ExecuteScalarAsync() as string;
        if (definition is null || !definition.Contains("INSTEAD OF UPDATE, DELETE", StringComparison.OrdinalIgnoreCase) ||
            !definition.Contains("THROW", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("History protection trigger missing, disabled, or definition unavailable.");
    }
    Console.WriteLine("PASS: status history protection trigger is enabled. Read-only metadata check; procedures were not executed.");
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_STOCKTAKE_DELETE_SQL_CHECK") == "1")
{
    var configuration = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true).AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true).AddEnvironmentVariables().Build();
    var connection = configuration.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    var parsed = new SqlConnectionStringBuilder(connection);
    parsed.InitialCatalog = "warehouse_db";
    parsed.TrustServerCertificate = true;
    await using var sql = new SqlConnection(parsed.ConnectionString);
    await sql.OpenAsync();
    await using (var identity = new SqlCommand("SELECT DB_NAME()", sql))
    {
        var databaseName = (string?)await identity.ExecuteScalarAsync();
        if (!string.Equals(databaseName, "warehouse_db", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing stock-take delete check outside warehouse_db (actual={databaseName}).");
    }

    var options = new DbContextOptionsBuilder<WarehouseDbContext>().UseSqlServer(sql).Options;
    await using var db = new WarehouseDbContext(options);
    await using var rollback = await db.Database.BeginTransactionAsync();
    var actor = await db.Users.AsNoTracking().Where(u => u.Status == "ACTIVE" && u.Role == "ADMIN")
        .Select(u => u.Id).FirstOrDefaultAsync();
    var product = await db.Products.AsNoTracking().Where(p => p.Status == "ACTIVE").Select(p => p.Id).FirstOrDefaultAsync();
    if (actor <= 0 || product <= 0)
        throw new InvalidOperationException("SQL stock-take delete check requires an active ADMIN and product.");

    var code = $"ST-CHECK-{Guid.NewGuid():N}"[..30];
    var take = new StockTake { Code = code, CreatedBy = actor, Status = OrderStatus.Draft, CreatedAt = AuditLogPolicy.NowGmt7() };
    take.StockTakeDetails.Add(new StockTakeDetail { ProductId = product, SystemQuantity = 0 });
    db.StockTakes.Add(take);
    await db.SaveChangesAsync();
    db.StatusHistories.Add(new StatusHistory
    {
        DocumentType = "STOCK_TAKE", DocumentId = take.Id, OldStatus = null, NewStatus = OrderStatus.Draft,
        ChangedBy = actor, ChangedAt = AuditLogPolicy.NowGmt7()
    });
    await db.SaveChangesAsync();

    var result = await new StockTakeRepository(db).DeleteDraftAsync(take.Id, actor, manageTransaction: false);
    if (result != DeleteStockTakeResult.Deleted || await db.StockTakes.AnyAsync(x => x.Id == take.Id) ||
        await db.StockTakeDetails.AnyAsync(x => x.StockTakeId == take.Id) ||
        !await db.StatusHistories.AnyAsync(x => x.DocumentType == "STOCK_TAKE" && x.DocumentId == take.Id))
        throw new InvalidOperationException("StockTake draft deletion did not preserve status_history while removing the draft and details.");

    await rollback.RollbackAsync();
    Console.WriteLine("PASS: SQL StockTake draft deletion preserved append-only status_history and removed details/parent; transaction rolled back.");
    return;
}

if (Environment.GetEnvironmentVariable("WAREHOUSE_SQL_READONLY_CHECK") == "1")
{
    var configuration = new ConfigurationBuilder()
        .SetBasePath(Path.GetFullPath("WarehouseManagement"))
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Development.json", optional: true)
        .AddUserSecrets<AuthController>(optional: true)
        .AddEnvironmentVariables().Build();
    var connection = configuration.GetConnectionString("WarehouseDb") ?? throw new InvalidOperationException("Missing database connection.");
    await using var sqlDb = new WarehouseDbContext(new DbContextOptionsBuilder<WarehouseDbContext>().UseSqlServer(connection)
        .AddInterceptors(new ReadOnlyCheckInterceptor()).Options);
    var source = await sqlDb.ExportOrders.AsNoTracking().Include(o => o.ExportOrderDetails)
        .FirstOrDefaultAsync(o => o.Status == "DRAFT" && o.ExportOrderDetails.Any());
    if (source is null) throw new InvalidOperationException("No draft export with details available for the read-only check.");
    var line = source.ExportOrderDetails.First();
    var inventory = await sqlDb.Inventories.AsNoTracking().Where(i => i.ProductId == line.ProductId).Select(i => (int?)i.Quantity).SingleOrDefaultAsync();
    if (inventory == int.MaxValue) throw new InvalidOperationException("Stock is too large for the read-only check.");
    var request = new UpdateExportOrderRequest
    {
        ExportDate = source.ExportDate, Destination = source.Destination, Reason = source.Reason,
        Details = [new() { Id = line.Id, Quantity = int.MaxValue, UnitPrice = line.UnitPrice }]
    };
    var result = await new OrderRepository(sqlDb).UpdateExportAsync(source.Id, request, true);
    if (result != UpdateOrderResult.InsufficientStock) throw new InvalidOperationException($"Expected insufficient stock, got {result}.");
    var unchanged = await sqlDb.ExportOrderDetails.AsNoTracking().SingleAsync(d => d.Id == line.Id);
    if (unchanged.Quantity != line.Quantity || unchanged.UnitPrice != line.UnitPrice) throw new InvalidOperationException("Read-only check changed the order.");
    Console.WriteLine("PASS: real SQL repository rejects an over-stock edit and preserves the original line.");
    return;
}

// Tests use the real MVC controllers, Razor views, cookie handler and password hasher,
// with in-memory repositories and a no-op transaction instead of SQL Server.
var state = new CheckState();
var hasher = new PasswordHasher<User>();
var adminPassword = NewPassword();
var employeePassword = NewPassword();
state.AddUser(1, "admin", "ADMIN", adminPassword, hasher);
state.AddUser(2, "employee", "EMPLOYEE", employeePassword, hasher);
var root = Path.GetFullPath("WarehouseManagement");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ApplicationName = typeof(AuthController).Assembly.GetName().Name,
    ContentRootPath = root, EnvironmentName = "Development"
});
builder.Logging.ClearProviders();
var expiryConfigOverrides = new Dictionary<string, string?>();
builder.Configuration.AddInMemoryCollection(expiryConfigOverrides);
builder.Services.Configure<ExpiryAlertOptions>(
    builder.Configuration.GetSection(ExpiryAlertOptions.SectionName));
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(AuthController).Assembly)
    .AddApplicationPart(typeof(CheckPagesController).Assembly);
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddAuthentication("MvcCookie").AddCookie("MvcCookie", options =>
{
    options.LoginPath = "/Auth/Login";
    options.EventsType = typeof(MvcCookieEvents);
    options.SlidingExpiration = false;
});
builder.Services.AddAuthorization();
builder.Services.AddSingleton(state);
builder.Services.AddSingleton<IUserStore, CheckUsers>();
builder.Services.AddSingleton<ILoginSessionStore, CheckSessions>();
builder.Services.AddSingleton<ISupplierStore, CheckSuppliers>();
builder.Services.AddSingleton<IUnitStore, CheckUnits>();
builder.Services.AddSingleton<IProductStore, CheckProducts>();
builder.Services.AddSingleton<CheckExpiryStore>();
builder.Services.AddSingleton<IExpiryAlertStore>(services => services.GetRequiredService<CheckExpiryStore>());
builder.Services.AddSingleton<CheckInventoryStore>();
builder.Services.AddSingleton<IInventoryStore>(services => services.GetRequiredService<CheckInventoryStore>());
builder.Services.AddSingleton<CheckStockTakeStore>(_ => StockTakeChecks.CreateSampleStore());
builder.Services.AddSingleton<IStockTakeStore>(services => services.GetRequiredService<CheckStockTakeStore>());
builder.Services.AddScoped<StockTakeService>();
builder.Services.AddSingleton<CheckReportStore>(_ => ExportChecks.CreateSampleReportStore());
builder.Services.AddSingleton<IReportStore>(services => services.GetRequiredService<CheckReportStore>());
builder.Services.AddSingleton<CheckAuditLogStore>(_ => ExportChecks.CreateSampleAuditStore());
builder.Services.AddSingleton<IAuditLogStore>(services => services.GetRequiredService<CheckAuditLogStore>());
builder.Services.AddSingleton<IDashboardStore, CheckDashboardStore>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddSingleton<IPasswordHasher<User>>(hasher);
builder.Services.AddScoped<WarehouseDbContext, CheckDb>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LoginSessionService>();
builder.Services.AddScoped<LogoutService>();
builder.Services.AddScoped<UserAccountService>();
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<UnitService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<ExpiryAlertService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddScoped<IOrderStore>(sp => sp.GetRequiredService<OrderRepository>());
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddSingleton<ExportFileBuilder>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddScoped<CategoryRepository>();
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped(typeof(CatalogRepository<>));
builder.Services.AddScoped(typeof(CatalogService<>));
builder.Services.AddScoped<MvcCookieEvents>();
await using var app = builder.Build();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var admin = Client(address);
using var employee = Client(address);
var passed = 0;
try
{
    await Check("Order entry rejects discontinued products and saves active drafts with details", async () =>
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new WarehouseDbContext(options);
        db.Products.AddRange(new Product { Id = 81, Name = "Coca", Sku = "C81", Status = "INACTIVE", ExportPrice = 10 },
            new Product { Id = 82, Name = "Tea", Sku = "T82", Status = "ACTIVE", ExportPrice = 12 });
        db.Suppliers.Add(new Supplier { Id = 1, Name = "Supplier", Status = "ACTIVE" });
        db.Inventories.Add(new Inventory { ProductId = 82, Quantity = 3 });
        await db.SaveChangesAsync();
        var repository = new OrderRepository(db);
        foreach (var import in new[] { true, false })
        {
            var result = await repository.CreateEntryAsync(new OrderEntryRequest { Code = "PX-INACTIVE", ExportDate = DateOnly.FromDateTime(DateTime.Today), ProductId = 81, Quantity = 1, SupplierId = 1, UnitPrice = 2, Destination = "Shop" }, 1, import);
            Assert(result != null && result.Contains("Coca") && result.Contains("ngừng"), "Discontinued product was accepted or not named.");
        }
        Assert(!await db.ImportOrders.AnyAsync() && !await db.ExportOrders.AnyAsync(), "Rejected order was saved.");
        var input = new OrderEntryRequest { Code = "PX-ACTIVE", ExportDate = DateOnly.FromDateTime(DateTime.Today), ProductId = 82, Quantity = 2, SupplierId = 1, UnitPrice = 2, Destination = "Shop" };
        Assert(await repository.CreateEntryAsync(input, 1, true) is null && await repository.CreateEntryAsync(input, 1, false) is null, "Active product rejected.");
        Assert((await db.ImportOrders.Include(o => o.ImportOrderDetails).SingleAsync()).ImportOrderDetails.Single().Quantity == 2, "Import detail not saved.");
        Assert((await db.ExportOrders.Include(o => o.ExportOrderDetails).SingleAsync()).ExportOrderDetails.Single().UnitPrice == 12, "Export price or detail incorrect.");
        input.Quantity = 4;
        Assert(await repository.CreateEntryAsync(input, 1, false) != null && await db.ExportOrders.CountAsync() == 1, "Overstock draft was saved.");
    });
    await Check("Order statuses display Vietnamese labels", () =>
    {
        Assert(OrderStatus.DisplayName("DRAFT") == "Nháp" && OrderStatus.DisplayName("PENDING") == "Chờ duyệt" &&
            OrderStatus.DisplayName("APPROVED") == "Đã duyệt" && OrderStatus.DisplayName("REJECTED") == "Bị từ chối" &&
            OrderStatus.DisplayName("CANCELLED") == "Đã hủy", "Order status label is incorrect.");
        return Task.CompletedTask;
    });
    await Check("Cancellation requires manager or admin, valid order ID and reason", async () =>
    {
        var service = new OrderService(null!);
        ClaimsPrincipal UserWithRole(string role) => new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)
        }, "test"));
        foreach (var isImport in new[] { true, false })
        {
            Assert(await service.CancelAsync(1, "reason", UserWithRole("EMPLOYEE"), isImport) == CancelOrderResult.Forbidden,
                "Employee could cancel an order.");
            Assert(await service.CancelAsync(0, "reason", UserWithRole("MANAGER"), isImport) == CancelOrderResult.NotFound,
                "Invalid order ID was accepted.");
            Assert(await service.CancelAsync(1, "  ", UserWithRole("ADMIN"), isImport) == CancelOrderResult.InvalidReason,
                "Blank reason was accepted.");
            Assert(await service.CancelAsync(1, new string('x', 501), UserWithRole("MANAGER"), isImport) == CancelOrderResult.InvalidReason,
                "Overlong reason was accepted.");
        }
    });
    await Check("Import creation persists supplied or generated code and authenticated creator", async () =>
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new WarehouseDbContext(options);
        db.Suppliers.AddRange(new Supplier { Id = 1, Name = "Active", Status = "ACTIVE" },
            new Supplier { Id = 2, Name = "Inactive", Status = "INACTIVE" });
        await db.SaveChangesAsync();
        var service = new OrderService(new OrderRepository(db));
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "7"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var date = new DateOnly(2026, 5, 3);
        Assert(await service.CreateImportAsync(new() { SupplierId = 1, ImportDate = date, Code = " PN-42 " }, user) == CreateOrderResult.Created,
            "Valid import was rejected.");
        var order = await db.ImportOrders.SingleAsync();
        Assert(order.Code == "PN-42" && order.SupplierId == 1 && order.ImportDate == date &&
            order.CreatedBy == 7 && order.Status == OrderStatus.Draft, "Import fields were not saved correctly.");
        Assert(await service.CreateImportAsync(new() { SupplierId = 1, ImportDate = date }, user) == CreateOrderResult.Created,
            "Generated code was rejected.");
        Assert((await db.ImportOrders.SingleAsync(o => o.Id != order.Id)).Code.StartsWith("PN-"), "Generated code missing.");
        Assert(await service.CreateImportAsync(new() { SupplierId = 2, ImportDate = date }, user) == CreateOrderResult.SupplierUnavailable,
            "Inactive supplier was accepted.");
        Assert(await service.CreateImportAsync(new() { SupplierId = 1, ImportDate = date, Code = " " }, user) == CreateOrderResult.Invalid,
            "Blank code was accepted.");
        Assert(await service.CreateImportAsync(new() { SupplierId = 1, ImportDate = date, Code = new string('x', 31) }, user) == CreateOrderResult.Invalid,
            "Overlong code was accepted.");
        Assert(await db.ImportOrders.CountAsync() == 2, "Invalid request changed the stored orders.");
    });
    await Check("Delivery creation accepts all permitted roles and persists supplied fields", async () =>
    {
        foreach (var role in new[] { "ADMIN", "MANAGER", "EMPLOYEE" })
        {
            var options = new DbContextOptionsBuilder<WarehouseDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
            await using var db = new WarehouseDbContext(options);
            var service = new OrderService(new OrderRepository(db));
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)
            }, "test"));
            var date = new DateOnly(2026, 6, 4);
            var result = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = " delivery ", Code = " PX-DEL-42 ", ExportDate = date, Destination = "  Cửa hàng trung tâm  "
            }, user);

            Assert(result == CreateOrderResult.Created, $"{role} could not create a delivery draft.");
            var order = await db.ExportOrders.SingleAsync();
            Assert(order.Code == "PX-DEL-42" && order.Type == "DELIVERY" && order.ExportDate == date &&
                order.Destination == "Cửa hàng trung tâm" && order.CreatedBy == 1 && order.Status == OrderStatus.Draft,
                $"Delivery fields were not persisted correctly for {role}.");
        }

        var invalidOptions = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var invalidDb = new WarehouseDbContext(invalidOptions);
        var invalidService = new OrderService(new OrderRepository(invalidDb));
        var employee = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var dateOnly = new DateOnly(2026, 6, 4);
        Assert(await invalidService.CreateExportAsync(new CreateExportOrderRequest { Type = "DELIVERY", ExportDate = dateOnly, Code = "PX-1" }, employee) == CreateOrderResult.Invalid,
            "Delivery without destination was accepted.");
        Assert(await invalidService.CreateExportAsync(new CreateExportOrderRequest { Type = "DELIVERY", ExportDate = dateOnly, Destination = "Shop" }, employee) == CreateOrderResult.Invalid,
            "Delivery without code was accepted.");
        Assert(await invalidService.CreateExportAsync(new CreateExportOrderRequest { Type = "DELIVERY", ExportDate = dateOnly, Code = new string('x', 31), Destination = "Shop" }, employee) == CreateOrderResult.Invalid,
            "Overlong delivery code was accepted.");
        Assert(!await invalidDb.ExportOrders.AnyAsync(), "Invalid delivery changed the stored orders.");
    });
    await Check("Order history rejects invalid users and order IDs before querying", async () =>
    {
        var service = new OrderService(null!);
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var employee = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "2"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        foreach (var isImport in new[] { true, false })
        {
            var forbidden = await service.GetStatusHistoryAsync(1, anonymous, isImport);
            Assert(forbidden.Result == OrderHistoryResult.Forbidden && forbidden.History.Count == 0, "Anonymous history access accepted.");
            var missing = await service.GetStatusHistoryAsync(0, employee, isImport);
            Assert(missing.Result == OrderHistoryResult.NotFound && missing.History.Count == 0, "Invalid order ID accepted.");
        }
    });
    await Check("Export stock validation combines product lines and handles missing stock", () =>
    {
        var stock = new Dictionary<int, int> { [1] = 10, [2] = 3 };
        Assert(OrderStockPolicy.FitsAvailableStock([(1, 4), (1, 6), (2, 3)], stock), "Available stock rejected.");
        Assert(!OrderStockPolicy.FitsAvailableStock([(1, 5), (1, 6)], stock), "Combined quantity exceeded stock.");
        Assert(!OrderStockPolicy.FitsAvailableStock([(3, 1)], stock), "Missing inventory accepted.");
        Assert(!OrderStockPolicy.FitsAvailableStock([(1, int.MaxValue), (1, int.MaxValue)], stock), "Large combined quantity accepted.");
        return Task.CompletedTask;
    });
    await Check("Reject requires manager role and a nonblank reason", async () =>
    {
        var service = new OrderService(null!);
        ClaimsPrincipal UserWithRole(string role) => new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)
        }, "test"));
        foreach (var isImport in new[] { true, false })
        {
            Assert(await service.RejectAsync(1, "reason", UserWithRole("EMPLOYEE"), isImport) == RejectOrderResult.Forbidden, "Employee could reject.");
            Assert(await service.RejectAsync(1, " \t ", UserWithRole("MANAGER"), isImport) == RejectOrderResult.InvalidReason, "Blank reason accepted.");
            Assert(await service.RejectAsync(1, new string('x', 501), UserWithRole("ADMIN"), isImport) == RejectOrderResult.InvalidReason, "Overlong reason accepted.");
        }
    });
    await Check("Employee cannot approve import or export orders", async () =>
    {
        var service = new OrderService(null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "2"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        Assert(await service.ApproveAsync(1, user, true) == ApproveOrderResult.Forbidden, "Employee could approve imports.");
        Assert(await service.ApproveAsync(1, user, false) == ApproveOrderResult.Forbidden, "Employee could approve exports.");
    });
    await Check("Order status policy allows only the specified transitions", () =>
    {
        string[] statuses = ["DRAFT", "PENDING", "APPROVED", "REJECTED", "CANCELLED"];
        var allowed = new HashSet<(string, string)>
        {
            ("DRAFT", "PENDING"), ("PENDING", "APPROVED"), ("PENDING", "REJECTED"),
            ("REJECTED", "DRAFT"), ("APPROVED", "CANCELLED")
        };
        foreach (var current in statuses)
        {
            Assert(OrderStatus.IsValid(current), $"Valid status {current} was rejected.");
            foreach (var next in statuses)
                Assert(OrderStatus.CanTransition(current, next) == allowed.Contains((current, next)), $"Incorrect transition {current} -> {next}.");
        }
        Assert(!OrderStatus.IsValid(null) && !OrderStatus.IsValid("UNKNOWN") && !OrderStatus.IsValid("draft"), "Invalid status was accepted.");
        Assert(!OrderStatus.CanTransition(null, "PENDING") && !OrderStatus.CanTransition("DRAFT", "UNKNOWN"), "Invalid transition was accepted.");
        return Task.CompletedTask;
    });
    await Check("New order details reject nonpositive quantities", async () =>
    {
        var service = new OrderService(null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var import = new AddImportDetailsRequest { Details = [new() { ProductId = 1, Quantity = 0, UnitPrice = 10 }] };
        var export = new AddExportDetailsRequest { Details = [new() { ProductId = 1, Quantity = -1 }] };
        Assert(await service.AddImportDetailsAsync(1, import, user) == AddDetailsResult.Invalid, "Import accepted zero quantity.");
        Assert(await service.AddExportDetailsAsync(1, export, user) == AddDetailsResult.Invalid, "Export accepted negative quantity.");
    });
    await Check("Import details reject invalid prices, dates and mixed invalid lines", async () =>
    {
        var service = new OrderService(null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var date = new DateOnly(2026, 1, 1);
        var invalidLines = new[]
        {
            new AddImportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = null },
            new AddImportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = -1 },
            new AddImportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = 1, ManufacturingDate = date, ExpiryDate = date },
            new AddImportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = 1, ManufacturingDate = date, ExpiryDate = date.AddDays(-1) }
        };
        foreach (var invalid in invalidLines)
        {
            var request = new AddImportDetailsRequest
            {
                Details = [new() { ProductId = 1, Quantity = 1, UnitPrice = 1 }, invalid]
            };
            Assert(await service.AddImportDetailsAsync(1, request, user) == AddDetailsResult.Invalid,
                "Invalid detail in a batch was accepted.");
        }
        Assert(await service.AddImportDetailsAsync(1, new AddImportDetailsRequest(), user) == AddDetailsResult.Invalid,
            "Empty detail list was accepted.");
    });
    await Check("Order updates reject nonpositive detail quantities before storage", async () =>
    {
        var service = new OrderService(null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var import = new UpdateImportOrderRequest { SupplierId = 1, ImportDate = DateOnly.FromDateTime(DateTime.Today), Details = [new() { Id = 1, Quantity = 0 }] };
        var export = new UpdateExportOrderRequest { ExportDate = DateOnly.FromDateTime(DateTime.Today), Details = [new() { Id = 1, Quantity = -1 }] };
        Assert(await service.UpdateImportAsync(1, import, user) == UpdateOrderResult.InvalidQuantity, "Import update should return InvalidQuantity for zero quantity.");
        Assert(await service.UpdateExportAsync(1, export, user) == UpdateOrderResult.InvalidQuantity, "Export update should return InvalidQuantity for negative quantity.");
    });
    await Check("Anonymous users cannot submit orders", async () =>
    {
        using var anonymous = Client(address);
        Assert((await Post(anonymous, "/ImportOrder/Submit/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous import submit was not rejected.");
        Assert((await Post(anonymous, "/ExportOrder/Submit/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous export submit was not rejected.");
        Assert((await Post(anonymous, "/ImportOrder/Copy/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous import copy was not rejected.");
        Assert((await Post(anonymous, "/ExportOrder/Copy/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous export copy was not rejected.");
        Assert((await Post(anonymous, "/ImportOrder/Delete/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous import delete was not rejected.");
        Assert((await Post(anonymous, "/ExportOrder/Delete/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous export delete was not rejected.");
        Assert((await Post(anonymous, "/ImportOrder/Update/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous import update was not rejected.");
        Assert((await Post(anonymous, "/ExportOrder/Update/1", new())).StatusCode == HttpStatusCode.Redirect, "Anonymous export update was not rejected.");
    });
    await Check("Login page uses a normal MVC form; POST requires antiforgery", async () =>
    {
        var html = await admin.GetStringAsync("/Auth/Login");
        Assert(html.Contains("action=\"/Auth/Login\"") && !html.Contains("api-client.js"), "Login still calls API.");
        Assert((await Post(admin, "/Auth/Login", new() { ["UsernameOrEmail"] = "admin", ["Password"] = adminPassword })).StatusCode == HttpStatusCode.BadRequest,
            "Login accepted missing antiforgery.");
    });
    await Check("Invalid login re-renders HTML without creating a session", async () =>
    {
        var html = await admin.GetStringAsync("/Auth/Login");
        var response = await Post(admin, "/Auth/Login", new() { ["__RequestVerificationToken"] = Token(html), ["UsernameOrEmail"] = "admin", ["Password"] = NewPassword() });
        Assert(response.StatusCode == HttpStatusCode.OK && state.Sessions.Count == 0, "Invalid login created session.");
    });
    await Check("Valid login creates a cookie/session and redirects to Home", async () =>
    {
        await Login(admin, "admin", adminPassword);
        Assert(state.Sessions.Count == 1, "Login session was not recorded.");
    });
    await Check("Order forms show inactive products disabled and preserve input on errors", async () =>
    {
        foreach (var kind in new[] { "import", "export" })
        {
            var pageResponse = await admin.GetAsync($"/CheckPages/OrderEntry?kind={kind}");
            var pageBody = await pageResponse.Content.ReadAsStringAsync();
            if (!pageResponse.IsSuccessStatusCode)
                throw new InvalidOperationException($"Order entry page ({kind}) returned HTTP {(int)pageResponse.StatusCode}: {pageBody}");
            var html = WebUtility.HtmlDecode(pageBody);
            Assert(html.Contains("Coca đã ngừng kinh doanh") && html.Contains("name=\"Quantity\""), "Error or quantity field is missing.");
            Assert(Regex.IsMatch(html, "<option[^>]*value=\"82\"[^>]*disabled[^>]*>"), "Inactive option is not disabled.");
            Assert(html.IndexOf("Active tea", StringComparison.Ordinal) < html.IndexOf("Inactive coca", StringComparison.Ordinal), "Inactive product not last.");
            Assert(html.Contains(kind == "import" ? "/ImportOrder/Create" : "/ExportOrder/Create"), "Wrong form endpoint.");
            if (kind == "export")
                Assert(html.Contains("name=\"Code\"") && html.Contains("name=\"ExportDate\""),
                    "Delivery form does not submit code and export date.");
            Assert(html.Contains(kind == "import" ? "id=\"createImportModal\"" : "id=\"createExportModal\""), "Create form modal is missing.");
            Assert(html.Contains(kind == "import" ? "for=\"createImportSupplierId\"" : "for=\"createExportCode\""), "Order fields are not associated with labels.");
        }
    });
    await Check("Dashboard displays distinct expiry counts and five earliest alert rows", async () =>
    {
        var store = app.Services.GetRequiredService<CheckExpiryStore>();
        store.Rows = Enumerable.Range(0, 6).Select(i => new VExpiryAlert
        {
            ProductId = i < 2 ? 1 : i, ImportDetailId = i + 1, Sku = $"SKU-{i}",
            ProductName = $"Expiry product {i}", ImportCode = $"IN-{i}",
            ExpiryDate = new DateOnly(2026, 12, 1).AddDays(i), DaysToExpiry = i - 2, CurrentStock = 10 + i
        }).ToList();
        var html = WebUtility.HtmlDecode(await admin.GetStringAsync("/Home/Index"));
        Assert(html.Contains("data-expiring-count=\"4\"") && html.Contains("data-expired-count=\"1\""), "Distinct counts incorrect.");
        Assert(html.Contains("data-warning-threshold-days=\"30\""), "Dashboard did not display configured warning threshold.");
        Assert(html.Contains("Expiry product 0") && html.Contains("Expiry product 4") && !html.Contains("Expiry product 5"), "Dashboard alert limit or order incorrect.");
        Assert(html.Contains("/Inventory") && html.Contains("Đã hết hạn") && html.Contains("Đã quá HSD") && html.Contains("Sắp hết hạn"), "Missing expiry link, status, or two-level distinction.");
        Assert(html.Contains("TỔNG TỒN SẢN PHẨM") && html.Contains("<strong>10</strong>"), "Dashboard is missing product current stock.");
        Assert(html.Contains("không tự suy ra số lượng xuất hủy (EXPIRED)"), "Dashboard is missing BR-18 reference caveat.");
        store.Rows = [];
        html = WebUtility.HtmlDecode(await admin.GetStringAsync("/Home/Index"));
        Assert(html.Contains("Không có cảnh báo hạn sử dụng") && html.Contains("data-expiring-count=\"0\""), "Empty state incorrect.");
    });
    await Check("Inventory expiry filters render selected ranges, two-level badges, and dynamic config threshold", async () =>
    {
        var store = app.Services.GetRequiredService<CheckExpiryStore>();
        store.Rows = new[] { -1, 0, 7, 8, 30, 31, 40 }.Select((days, index) => new VExpiryAlert
        {
            ProductId = index + 1, ImportDetailId = index + 1, Sku = $"TEST-{index}",
            ProductName = $"Expiry item {index}", ImportCode = $"IN-{index}",
            ExpiryDate = new DateOnly(2026, 12, 1).AddDays(days), DaysToExpiry = days, CurrentStock = 20 + index
        }).ToList();
        foreach (var (filter, included, excluded) in new[]
        {
            ("expired", "Expiry item 0", "Expiry item 1"),
            ("expiring", "Expiry item 4", "Expiry item 0"),
            ("urgent", "Expiry item 2", "Expiry item 3"),
            ("soon", "Expiry item 4", "Expiry item 2")
        })
        {
            var html = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Inventory/Index?filter={filter}"));
            Assert(html.Contains(included) && !html.Contains(excluded) && !html.Contains("Expiry item 5"), $"Invalid {filter} filter results.");
            Assert(html.Contains("expiry-refresh.js") &&
                   html.Contains("Tổng tồn của sản phẩm gộp tất cả các lô") &&
                   html.Contains("Cảnh báo HSD chỉ để tham khảo") &&
                   html.Contains("kiểm tra từng lô tại kho trước khi xác định số lượng xuất hủy") &&
                   html.Contains("aria-describedby=\"expiry-stock-notice\""),
                "Inventory must explain aggregate stock, reference-only expiry alerts, and physical lot verification.");
        }

        // Verify two-level badges and product stock on all filter
        var allHtml = WebUtility.HtmlDecode(await admin.GetStringAsync("/Inventory/Index?filter=all"));
        Assert(allHtml.Contains("data-warning-threshold-days=\"30\"") &&
               allHtml.Contains("Đã quá HSD") &&
               allHtml.Contains("Sắp hết hạn") &&
               allHtml.Contains("<strong>20</strong>"),
            "Inventory expiry table missing configured threshold, two-level badges, or current stock.");

        // Dynamically change configured threshold: 30 -> 15 -> 45 -> 5 -> restore 30
        var configRoot = (IConfigurationRoot)app.Configuration;
        try
        {
            app.Configuration["ExpiryAlerts:WarningThresholdDays"] = "15";
            configRoot.Reload();
            var html15 = WebUtility.HtmlDecode(await admin.GetStringAsync("/Inventory/Index?filter=all"));
            Assert(html15.Contains("data-warning-threshold-days=\"15\"") &&
                   html15.Contains("Expiry item 3") &&
                   !html15.Contains("Expiry item 4") &&
                   html15.Contains("8–15 ngày"),
                "Lowering WarningThresholdDays to 15 did not update Inventory UI scope.");

            app.Configuration["ExpiryAlerts:WarningThresholdDays"] = "45";
            configRoot.Reload();
            var html45 = WebUtility.HtmlDecode(await admin.GetStringAsync("/Inventory/Index?filter=all"));
            Assert(html45.Contains("data-warning-threshold-days=\"45\"") &&
                   html45.Contains("Expiry item 5") &&
                   html45.Contains("Expiry item 6") &&
                   html45.Contains("8–45 ngày"),
                "Raising WarningThresholdDays to 45 did not expand Inventory UI scope.");

            var home45 = WebUtility.HtmlDecode(await admin.GetStringAsync("/Home/Index"));
            Assert(home45.Contains("data-warning-threshold-days=\"45\"") &&
                   home45.Contains("data-expiring-count=\"6\"") &&
                   home45.Contains("data-expired-count=\"1\""),
                "Raising WarningThresholdDays to 45 did not update Dashboard KPI counts.");

            app.Configuration["ExpiryAlerts:WarningThresholdDays"] = "5";
            configRoot.Reload();
            var html5 = WebUtility.HtmlDecode(await admin.GetStringAsync("/Inventory/Index?filter=all"));
            Assert(html5.Contains("data-warning-threshold-days=\"5\"") &&
                   html5.Contains("Hết hạn hôm nay – 5 ngày") &&
                   !html5.Contains("8–5 ngày") &&
                   !html5.Contains("Expiry item 2"),
                "Setting WarningThresholdDays below UrgentThresholdDays did not clamp urgent label or scope.");
        }
        finally
        {
            app.Configuration["ExpiryAlerts:WarningThresholdDays"] = "30";
            configRoot.Reload();
        }

        store.Rows = [];
        var empty = WebUtility.HtmlDecode(await admin.GetStringAsync("/Inventory/Index?filter=soon"));
        Assert(empty.Contains("Không có cảnh báo phù hợp"), "Missing inventory empty state.");
    });
    await Check("Inventory endpoint enforces login and accepts valid or invalid inventory query parameters", async () =>
    {
        using var anonymous = Client(address);
        Assert((await anonymous.GetAsync("/Inventory/Index")).StatusCode == HttpStatusCode.Redirect,
            "Anonymous user was allowed to open /Inventory/Index.");

        var invStore = app.Services.GetRequiredService<CheckInventoryStore>();
        invStore.Rows =
        [
            new VInventoryStatus { ProductId = 1, Sku = "SKU-1", ProductName = "Prod 1", CategoryId = 1, CategoryName = "Cat 1", UnitName = "Cái", ProductStatus = "ACTIVE", Quantity = 12, CostPrice = 1000m, StockValue = 12000m }
        ];
        Assert((await admin.GetAsync("/Inventory/Index?categoryId=1&productId=1&keyword=SKU")).StatusCode == HttpStatusCode.OK,
            "Admin could not query /Inventory/Index with inventory filters.");
        Assert((await admin.GetAsync("/Inventory/Index?productId=not-a-number")).StatusCode == HttpStatusCode.OK,
            "Invalid inventory query parameter caused server error.");

        // Default tab is current inventory; alert filter queries open expiry tab; explicit tab query activates requested tab
        var defaultInvHtml = await admin.GetStringAsync("/Inventory/Index");
        Assert(defaultInvHtml.Contains("id=\"tab-inventory\"") &&
               defaultInvHtml.Contains("aria-selected=\"true\"\r\n            aria-controls=\"inventory\"") ||
               Regex.IsMatch(defaultInvHtml, "id=\"tab-inventory\"[^>]*aria-selected=\"true\""),
            "Default /Inventory/Index did not activate Tồn hiện tại tab.");
        var expiredInvHtml = await admin.GetStringAsync("/Inventory/Index?filter=expired");
        Assert(Regex.IsMatch(expiredInvHtml, "id=\"expiry-alerts-heading\"[^>]*aria-selected=\"true\""),
            "/Inventory/Index?filter=expired did not activate Hạn sử dụng tab.");
        var lowTabHtml = await admin.GetStringAsync("/Inventory/Index?tab=low-stock-alerts");
        Assert(Regex.IsMatch(lowTabHtml, "id=\"tab-low-stock-alerts\"[^>]*aria-selected=\"true\""),
            "/Inventory/Index?tab=low-stock-alerts did not activate Tồn thấp tab.");
    });
    await Check("User page renders database data and MVC forms with no API URLs", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        Assert(html.Contains("employee") && html.Contains("/User/Create") && html.Contains("/User/AssignRole"), "User page not server-rendered.");
        Assert(!html.Contains("/api/") && !html.Contains("data-api-url"), "User page still refers to API.");
    });
    await Check("Employee cannot access or modify user administration", async () =>
    {
        await Login(employee, "employee", employeePassword);
        Assert((await employee.GetAsync("/User/Index")).StatusCode == HttpStatusCode.Forbidden, "Employee read admin page.");
        Assert((await Post(employee, "/User/Create", new())).StatusCode == HttpStatusCode.Forbidden, "Employee wrote admin endpoint.");
    });
    await Check("Cancel endpoints enforce roles, antiforgery and reason", async () =>
    {
        var managerPassword = NewPassword();
        state.AddUser(98, "cancel-manager", "MANAGER", managerPassword, hasher);
        using var manager = Client(address);
        await Login(manager, "cancel-manager", managerPassword);
        var adminToken = Token(await admin.GetStringAsync("/Account/Profile"));
        var managerToken = Token(await manager.GetStringAsync("/Account/Profile"));
        foreach (var path in new[] { "/ImportOrder/Cancel/1", "/ExportOrder/Cancel/1" })
        {
            Assert((await Post(employee, path, new() { ["reason"] = "test" })).StatusCode == HttpStatusCode.Forbidden,
                "Employee reached cancellation endpoint.");
            Assert((await Post(admin, path, new() { ["reason"] = "test" })).StatusCode == HttpStatusCode.BadRequest,
                "Cancellation accepted a missing antiforgery token.");
            Assert((await Post(admin, path, new() { ["__RequestVerificationToken"] = adminToken, ["reason"] = " " })).StatusCode == HttpStatusCode.BadRequest,
                "Admin cancellation accepted a blank reason.");
            Assert((await Post(manager, path, new() { ["__RequestVerificationToken"] = managerToken, ["reason"] = " " })).StatusCode == HttpStatusCode.BadRequest,
                "Manager cancellation accepted a blank reason.");
        }
        state.Users.Remove(98);
    });
    await Check("Supplier writes require ADMIN/MANAGER and validate antiforgery and input", async () =>
    {
        Assert((await Post(employee, "/Supplier/Create", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee created a supplier.");
        Assert((await Post(employee, "/Supplier/Update/1", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee updated a supplier.");
        Assert((await Post(employee, "/Supplier/Deactivate/1", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee deactivated a supplier.");
        Assert((await Post(admin, "/Supplier/Create", new())).StatusCode == HttpStatusCode.BadRequest,
            "Supplier create accepted missing antiforgery.");

        var html = await admin.GetStringAsync("/User/Index");
        var response = await Post(admin, "/Supplier/Create", new()
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Create.Name"] = "   ",
            ["Create.Email"] = "invalid-email",
            ["Create.Status"] = "UNKNOWN"
        });
        Assert(response.StatusCode == HttpStatusCode.OK,
            $"Supplier create did not re-render invalid input: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        Assert(state.Suppliers.Count == 0, "Invalid supplier was saved.");
        response = await Post(admin, "/Supplier/Create", new()
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Create.Name"] = "Missing status"
        });
        Assert(response.StatusCode == HttpStatusCode.OK && state.Suppliers.Count == 0,
            "Supplier create did not re-render missing status.");

        response = await Post(admin, "/Supplier/Create", new()
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Create.Name"] = "  Nhà cung cấp A  ",
            ["Create.Email"] = "supplier@example.test",
            ["Create.Phone"] = "  0123456789  ",
            ["Create.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found && state.Suppliers.Count == 1,
            "Admin could not create a supplier.");
        var supplier = state.Suppliers.Values.Single();
        Assert(supplier.Name == "Nhà cung cấp A" && supplier.Email == "supplier@example.test" &&
            supplier.Phone == "0123456789",
            "Supplier fields were not normalized.");
        var supplierPage = await admin.GetStringAsync("/Supplier/Index");
        Assert(WebUtility.HtmlDecode(supplierPage).Contains("Nhà cung cấp A"), "Supplier page did not display the saved supplier.");

        response = await Post(admin, $"/Supplier/Update/{supplier.Id}", new()
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Edit.Name"] = "Nhà cung cấp B",
            ["Edit.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found && supplier.Name == "Nhà cung cấp B",
            "Admin could not update a supplier.");

        response = await Post(admin, $"/Supplier/Deactivate/{supplier.Id}", new()
        {
            ["__RequestVerificationToken"] = Token(html)
        });
        Assert(response.StatusCode == HttpStatusCode.Found && supplier.Status == "INACTIVE" &&
            state.Suppliers.ContainsKey(supplier.Id), "Deactivation did not preserve supplier history.");
    });
    await Check("Unit writes require ADMIN/MANAGER, antiforgery and valid name/status", async () =>
    {
        Assert((await Post(employee, "/Unit/Create", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee created a unit.");
        Assert((await Post(employee, "/Unit/Update/1", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee updated a unit.");
        Assert((await Post(employee, "/Unit/Deactivate/1", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee deactivated a unit.");
        Assert((await Post(admin, "/Unit/Create", new())).StatusCode == HttpStatusCode.BadRequest,
            "Unit create accepted missing antiforgery.");

        var html = await admin.GetStringAsync("/User/Index");
        var token = Token(html);
        var response = await Post(admin, "/Unit/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "   ",
            ["Create.Status"] = "UNKNOWN"
        });
        Assert(response.StatusCode == HttpStatusCode.BadRequest && state.Units.Count == 0,
            "Unit create accepted blank name or invalid status.");
        response = await Post(admin, "/Unit/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "Missing status"
        });
        Assert(response.StatusCode == HttpStatusCode.BadRequest && state.Units.Count == 0,
            "Unit create accepted missing status.");

        response = await Post(admin, "/Unit/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "  Thùng  ",
            ["Create.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found && state.Units.Values.Single().Name == "Thùng",
            "Admin could not create a normalized unit.");
        response = await Post(admin, "/Unit/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "thùng",
            ["Create.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Conflict && state.Units.Count == 1,
            "Duplicate unit name was accepted.");

        var unit = state.Units.Values.Single();
        response = await Post(admin, $"/Unit/Update/{unit.Id}", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Edit.Name"] = "Hộp",
            ["Edit.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found && unit.Name == "Hộp",
            "Admin could not update a unit.");
        response = await Post(admin, $"/Unit/Deactivate/{unit.Id}", new()
        {
            ["__RequestVerificationToken"] = token
        });
        Assert(response.StatusCode == HttpStatusCode.Found && unit.Status == "INACTIVE" &&
            state.Units.ContainsKey(unit.Id), "Unit deactivation did not preserve data.");
    });
    var createdPassword = NewPassword();
    await Check("Create form validates on server and preserves non-sensitive input", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        var values = CreateFields(Token(html), createdPassword);
        values["Create.Password"] = "x";
        var response = await Post(admin, "/User/Create", values);
        var body = await response.Content.ReadAsStringAsync();
        Assert(response.StatusCode == HttpStatusCode.OK && state.Users.Count == 2, "Weak password created user.");
        Assert(body.Contains("createUserModal") && body.Contains("new-user"), "Invalid form lost input.");
    });
    await Check("Create form binds fields, hashes password and redirects after saving", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        var response = await Post(admin, "/User/Create", CreateFields(Token(html), createdPassword));
        Assert(response.StatusCode == HttpStatusCode.Found && response.Headers.Location!.ToString().Contains("/User"), "Create did not redirect.");
        var user = state.Users.Values.Single(user => user.Username == "new-user");
        Assert(hasher.VerifyHashedPassword(user, user.PasswordHash, createdPassword) != PasswordVerificationResult.Failed,
            "Password was not hashed correctly.");
    });
    var targetId = state.Users.Values.Single(user => user.Username == "new-user").Id;
    await Check("Duplicate account errors appear inside the reopened create/edit modal", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        var response = await Post(admin, "/User/Create", CreateFields(Token(html), NewPassword()));
        var body = await response.Content.ReadAsStringAsync();
        Assert(response.StatusCode == HttpStatusCode.OK && state.Users.Count == 3, "Duplicate account was saved.");
        Assert(Form(body, "createUserForm").Contains("Tên đăng nhập hoặc email đã tồn tại."), "Create error is outside its modal.");
        Assert(body.Contains("data-open-modal=\"createUserModal\""), "Invalid create modal will not reopen.");

        html = await admin.GetStringAsync("/User/Index");
        response = await Post(admin, "/User/Update", new()
        {
            ["__RequestVerificationToken"] = Token(html), ["id"] = targetId.ToString(), ["Edit.Username"] = "new-user",
            ["Edit.FullName"] = "Unsaved name", ["Edit.Email"] = "admin@example.test", ["Edit.Role"] = "EMPLOYEE"
        });
        body = await response.Content.ReadAsStringAsync();
        Assert(response.StatusCode == HttpStatusCode.OK && state.Users[targetId].Email == "new@example.test", "Duplicate email was saved.");
        Assert(Form(body, "editUserForm").Contains("Tên đăng nhập hoặc email đã tồn tại."), "Edit error is outside its modal.");
        Assert(body.Contains("data-open-modal=\"editUserModal\""), "Invalid edit modal will not reopen.");
    });
    await Check("Account update requires both password fields or neither", async () =>
    {
        var password = NewPassword();
        var originalHash = state.Users[targetId].PasswordHash;
        foreach (var pair in new[] { (New: "", Confirm: password), (New: password, Confirm: ""), (New: password, Confirm: NewPassword()) })
        {
            var html = await admin.GetStringAsync("/User/Index");
            var response = await Post(admin, "/User/Update", new()
            {
                ["__RequestVerificationToken"] = Token(html), ["id"] = targetId.ToString(), ["Edit.Username"] = "new-user",
                ["Edit.FullName"] = "Must not save", ["Edit.Email"] = "new@example.test", ["Edit.Role"] = "EMPLOYEE",
                ["Edit.NewPassword"] = pair.New, ["confirmPassword"] = pair.Confirm
            });
            var body = await response.Content.ReadAsStringAsync();
            Assert(response.StatusCode == HttpStatusCode.OK, "Incomplete or mismatched password pair was accepted.");
            Assert(state.Users[targetId].PasswordHash == originalHash && state.Users[targetId].FullName == "New user", "Rejected form saved changes.");
            Assert(Form(body, "editUserForm").Contains("Mật khẩu xác nhận không khớp."), "Password error is not inside edit modal.");
        }
        var validHtml = await admin.GetStringAsync("/User/Index");
        var validResponse = await Post(admin, "/User/Update", new()
        {
            ["__RequestVerificationToken"] = Token(validHtml), ["id"] = targetId.ToString(), ["Edit.Username"] = "new-user",
            ["Edit.FullName"] = "New user", ["Edit.Email"] = "new@example.test", ["Edit.Role"] = "EMPLOYEE",
            ["Edit.NewPassword"] = password, ["confirmPassword"] = password
        });
        Assert(validResponse.StatusCode == HttpStatusCode.Found, "Matching password pair was rejected.");
        Assert(hasher.VerifyHashedPassword(state.Users[targetId], state.Users[targetId].PasswordHash, password) != PasswordVerificationResult.Failed,
            "Matching password pair was not saved.");
    });
    await Check("Update form binds Edit prefix and saves changes", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        var response = await Post(admin, "/User/Update", new()
        {
            ["__RequestVerificationToken"] = Token(html), ["id"] = targetId.ToString(), ["Edit.Username"] = "new-user",
            ["Edit.FullName"] = "Updated name", ["Edit.Email"] = "new@example.test", ["Edit.Role"] = "EMPLOYEE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found && state.Users[targetId].FullName == "Updated name", "Edit form did not bind.");
    });
    await Check("Role form changes only role and rejects self-demotion", async () =>
    {
        var html = await admin.GetStringAsync("/User/Index");
        await Post(admin, "/User/AssignRole", new() { ["__RequestVerificationToken"] = Token(html), ["id"] = targetId.ToString(), ["AssignRole.Role"] = "MANAGER" });
        Assert(state.Users[targetId].Role == "MANAGER" && state.Users[targetId].FullName == "Updated name", "Role assignment overwrote profile.");
        html = await admin.GetStringAsync("/User/Index");
        await Post(admin, "/User/AssignRole", new() { ["__RequestVerificationToken"] = Token(html), ["id"] = "1", ["AssignRole.Role"] = "EMPLOYEE" });
        Assert(state.Users[1].Role == "ADMIN", "Admin demoted their own account.");
    });
    await Check("Manager may manage suppliers, and missing suppliers return 404", async () =>
    {
        var managerPassword = NewPassword();
        state.AddUser(4, "manager", "MANAGER", managerPassword, hasher);
        using var manager = Client(address);
        await Login(manager, "manager", managerPassword);
        Assert((await manager.GetAsync("/Supplier/Index")).StatusCode == HttpStatusCode.OK,
            "Manager could not open supplier page.");
        var html = await manager.GetStringAsync("/Account/Profile");
        var token = Token(html);
        var response = await Post(manager, "/Supplier/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "Manager supplier",
            ["Create.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found &&
            state.Suppliers.Values.Any(supplier => supplier.Name == "Manager supplier"),
            "Manager could not create a supplier.");
        response = await Post(manager, "/Supplier/Update/999", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Edit.Name"] = "Unknown supplier",
            ["Edit.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.NotFound, "Missing supplier update did not return 404.");
        Assert((await Post(manager, "/Supplier/Deactivate/999", new()
        {
            ["__RequestVerificationToken"] = token
        })).StatusCode == HttpStatusCode.NotFound, "Missing supplier deactivation did not return 404.");
    });
    await Check("Manager may manage units, and missing units return 404", async () =>
    {
        using var manager = Client(address);
        var managerPassword = NewPassword();
        state.AddUser(5, "unit-manager", "MANAGER", managerPassword, hasher);
        await Login(manager, "unit-manager", managerPassword);
        var token = Token(await manager.GetStringAsync("/Account/Profile"));
        var response = await Post(manager, "/Unit/Create", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Create.Name"] = "Chai",
            ["Create.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Found &&
            state.Units.Values.Any(unit => unit.Name == "Chai"), "Manager could not create a unit.");
        var firstUnit = state.Units.Values.Single(unit => unit.Name == "Hộp");
        response = await Post(manager, $"/Unit/Update/{firstUnit.Id}", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Edit.Name"] = "Chai",
            ["Edit.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.Conflict && firstUnit.Name == "Hộp",
            "Duplicate unit update was accepted.");
        response = await Post(manager, $"/Unit/Update/{firstUnit.Id}", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Edit.Name"] = "Hộp"
        });
        Assert(response.StatusCode == HttpStatusCode.BadRequest && firstUnit.Status == "INACTIVE",
            "Unit update without status reactivated an inactive unit.");
        response = await Post(manager, "/Unit/Update/999", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Edit.Name"] = "Unknown unit",
            ["Edit.Status"] = "ACTIVE"
        });
        Assert(response.StatusCode == HttpStatusCode.NotFound, "Missing unit update did not return 404.");
        Assert((await Post(manager, "/Unit/Deactivate/999", new()
        {
            ["__RequestVerificationToken"] = token
        })).StatusCode == HttpStatusCode.NotFound, "Missing unit deactivation did not return 404.");
    });
    await Check("Discontinued products remain historical but cannot be selected for new transactions", async () =>
    {
        var product = new Product { Id = 41, Sku = "OLD-41", Name = "Old product", Status = "ACTIVE" };
        var history = new ImportOrderDetail { Id = 1, ProductId = product.Id, Product = product };
        state.Products[product.Id] = product;
        using var scope = app.Services.CreateScope();
        var products = scope.ServiceProvider.GetRequiredService<ProductService>();
        Assert((await products.GetAvailableForTransactionAsync(product.Id)) is not null,
            "Active product was not available for a new transaction.");
        Assert((await Post(employee, $"/Product/Deactivate/{product.Id}", new())).StatusCode == HttpStatusCode.Forbidden && product.Status == "ACTIVE",
            "Employee discontinued a product.");
        Assert((await Post(admin, $"/Product/Deactivate/{product.Id}", new())).StatusCode == HttpStatusCode.BadRequest && product.Status == "ACTIVE",
            "Product deactivation accepted a request without antiforgery.");
        var token = Token(await admin.GetStringAsync("/Account/Profile"));
        var response = await Post(admin, $"/Product/Deactivate/{product.Id}", new() { ["__RequestVerificationToken"] = token });
        Assert(response.StatusCode == HttpStatusCode.Found && product.Status == "INACTIVE",
            $"Admin did not discontinue the product: HTTP {(int)response.StatusCode}, status {product.Status}.");
        Assert(state.Products.ContainsKey(product.Id) && history.ProductId == product.Id && history.Product == product,
            "Product deactivation removed historical data.");
        Assert((await products.GetAvailableForTransactionAsync(product.Id)) is null &&
            !(await products.GetActiveAsync()).Any(item => item.Id == product.Id) &&
            (await products.GetByIdAsync(product.Id)) is not null,
            "Inactive product is selectable or missing from historical lookup.");
    });
    await Check("Admin can reactivate a discontinued product without losing history", async () =>
    {
        var product = new Product { Id = 43, Sku = "OLD-43", Name = "Reactivate product", Status = "INACTIVE" };
        var history = new ImportOrderDetail { Id = 2, ProductId = product.Id, Product = product };
        state.Products[product.Id] = product;
        var html = await admin.GetStringAsync("/CheckPages/Product?inactive=true");
        Assert(html.Contains("/Product/Activate"), "Inactive product has no reactivation form.");
        Assert((await Post(employee, $"/Product/Activate/{product.Id}", new())).StatusCode == HttpStatusCode.Forbidden, "Employee could reactivate a product.");
        Assert((await Post(admin, $"/Product/Activate/{product.Id}", new())).StatusCode == HttpStatusCode.BadRequest, "Reactivation accepted a request without antiforgery.");
        var response = await Post(admin, $"/Product/Activate/{product.Id}", new() { ["__RequestVerificationToken"] = Token(html) });
        Assert(response.StatusCode == HttpStatusCode.Found && product.Status == "ACTIVE", "Product was not reactivated.");
        Assert(history.ProductId == product.Id && history.Product == product, "Reactivation changed history.");
        using var scope = app.Services.CreateScope();
        Assert((await scope.ServiceProvider.GetRequiredService<ProductService>().GetAvailableForTransactionAsync(product.Id)) is not null, "Reactivated product remains unavailable.");
    });
    await Check("Manager can discontinue products and repeated requests keep them inactive", async () =>
    {
        var managerPassword = NewPassword();
        state.AddUser(6, "product-manager", "MANAGER", managerPassword, hasher);
        using var manager = Client(address);
        await Login(manager, "product-manager", managerPassword);
        var token = Token(await manager.GetStringAsync("/Account/Profile"));
        var product = new Product { Id = 42, Sku = "OLD-42", Name = "Another product", Status = "ACTIVE" };
        state.Products[product.Id] = product;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await Post(manager, $"/Product/Deactivate/{product.Id}", new() { ["__RequestVerificationToken"] = token });
            Assert(response.StatusCode == HttpStatusCode.Found && product.Status == "INACTIVE" && state.Products.ContainsKey(product.Id),
                "Manager could not discontinue a product idempotently.");
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await Post(manager, $"/Product/Activate/{product.Id}", new() { ["__RequestVerificationToken"] = token });
            Assert(response.StatusCode == HttpStatusCode.Found && product.Status == "ACTIVE" && state.Products.ContainsKey(product.Id),
                "Manager could not reactivate a product idempotently.");
        }
        var missingResponse = await Post(manager, "/Product/Activate/999", new() { ["__RequestVerificationToken"] = token });
        Assert(missingResponse.StatusCode == HttpStatusCode.Found && !state.Products.ContainsKey(999), "Reactivation created a missing product.");
    });
    await Check("Deactivate and activate forms preserve existing account guards", async () =>
    {
        foreach (var action in new[] { "Deactivate", "Activate" })
        {
            var html = await admin.GetStringAsync("/User/Index");
            var response = await Post(admin, "/User/" + action, new() { ["__RequestVerificationToken"] = Token(html), ["id"] = targetId.ToString() });
            Assert(response.StatusCode == HttpStatusCode.Found, "Account state action did not redirect.");
            Assert(state.Users[targetId].Status == (action == "Deactivate" ? "INACTIVE" : "ACTIVE"), "Account status did not change.");
        }
    });
    await Check("Password form checks confirmation and redirects after valid change", async () =>
    {
        var html = await admin.GetStringAsync("/Account/Profile");
        var changedPassword = NewPassword();
        var values = new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(html), ["CurrentPassword"] = adminPassword,
            ["NewPassword"] = changedPassword, ["ConfirmPassword"] = NewPassword() };
        Assert((await Post(admin, "/Account/ChangePassword", values)).StatusCode == HttpStatusCode.OK, "Invalid confirmation accepted.");
        Assert(hasher.VerifyHashedPassword(state.Users[1], state.Users[1].PasswordHash, adminPassword) != PasswordVerificationResult.Failed,
            "Invalid confirmation changed password.");
        values["ConfirmPassword"] = changedPassword;
        var response = await Post(admin, "/Account/ChangePassword", values);
        Assert(response.StatusCode == HttpStatusCode.Found, "Valid password form did not redirect.");
        Assert(hasher.VerifyHashedPassword(state.Users[1], state.Users[1].PasswordHash, changedPassword) != PasswordVerificationResult.Failed, "Password not saved.");
    });
    await Check("Product Razor renders typed form fields and checkbox true/false values", async () =>
    {
        var html = await admin.GetStringAsync("/CheckPages/Product");
        Assert(html.Contains("/Product/Create") && html.Contains("/Product/Update") && !html.Contains("data-create-url"), "Product still uses API-style URLs.");
        Assert(html.Contains("name=\"Create.CostPrice\"") && html.Contains("name=\"Edit.HasExpiry\""), "Product form prefixes missing.");
        Assert(html.Contains("name=\"Create.HasExpiry\" value=\"false\""), "Unchecked checkbox value missing.");
    });
    await Check("Product validation summaries and field errors render inside the active modal", async () =>
    {
        foreach (var kind in new[] { "create", "edit" })
        {
            var html = await admin.GetStringAsync("/CheckPages/Product?invalidModal=" + kind);
            var form = Form(html, kind + "ProductForm");
            Assert(form.Contains("SKU already exists.") && form.Contains("Price cannot be negative."), "Product errors are outside the active modal.");
            Assert(Regex.IsMatch(form, "class=\"validation-error field-validation-error\"[^>]*data-valmsg-for=\"(?:Create|Edit).CostPrice\""),
                "Product field error does not have Razor's error visibility class.");
            Assert(html.Contains("data-open-modal=\"" + kind + "ProductModal\""), "Invalid product modal will not reopen.");
        }
    });
    await Check("Expired/UTC+7 renewal markers and concurrent requests renew one stable session", async () =>
    {
        using var scope = app.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<LoginSessionService>();
        var login = await sessions.CreateAsync(state.Users[1]);
        var events = scope.ServiceProvider.GetRequiredService<MvcCookieEvents>();
        var background = Cookie(scope.ServiceProvider, login, DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"));
        background.Request.RouteValues["controller"] = "Notification";
        await events.ValidatePrincipal(background);
        Assert(background.Principal is not null && !background.ShouldRenew, "Bell refresh extended the idle session.");
        var contexts = Enumerable.Range(0, 32).Select(_ => Cookie(scope.ServiceProvider, login,
            DateTimeOffset.UtcNow.AddMinutes(-1).ToOffset(TimeSpan.FromHours(7)).ToString("O"))).ToArray();
        await Task.WhenAll(contexts.Select(context => events.ValidatePrincipal(context)));
        Assert(contexts.All(context => context.Principal is not null && context.ShouldRenew), "Concurrent renewal signed user out.");
        Assert(contexts.All(context => context.Principal!.FindFirstValue("sid") == login.SessionId), "Renewal changed session identity.");
        await scope.ServiceProvider.GetRequiredService<ILoginSessionStore>().RevokeAsync(login.SessionId, login.UserId);
        var revoked = Cookie(scope.ServiceProvider, login, DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"));
        await events.ValidatePrincipal(revoked);
        Assert(revoked.Principal is null, "Revoked session was restored.");
    });
    await Check("Report and lookup exports enforce RBAC, hide Employee UI buttons, validate params, and return valid Excel/PDF", async () =>
    {
        var managerPassword = NewPassword();
        state.AddUser(97, "export-manager", "MANAGER", managerPassword, hasher);
        using var manager = Client(address);
        await Login(manager, "export-manager", managerPassword);

        var invStore = app.Services.GetRequiredService<CheckInventoryStore>();
        var sampleInv = ExportChecks.CreateSampleInventoryStore();
        invStore.Rows = sampleInv.Rows;
        invStore.Movements = sampleInv.Movements;

        // UI visibility: Admin & Manager see export buttons; Employee does not
        var adminReportHtml = await admin.GetStringAsync("/Report/Index");
        Assert(adminReportHtml.Contains("formaction=\"/Report/Export\"") &&
               adminReportHtml.Contains("value=\"xlsx\"") &&
               adminReportHtml.Contains("value=\"pdf\""),
            "Report page missing Excel/PDF export buttons for Admin.");

        var managerInvHtml = await manager.GetStringAsync("/Inventory/Index?ProductId=1");
        Assert(managerInvHtml.Contains("formaction=\"/Inventory/Export\"") &&
               managerInvHtml.Contains("/Inventory/ExportMovements"),
            "Inventory page missing Excel/PDF export controls for Manager.");

        var employeeInvHtml = await employee.GetStringAsync("/Inventory/Index?ProductId=1");
        Assert(!employeeInvHtml.Contains("/Inventory/Export") &&
               !employeeInvHtml.Contains("btn-export-excel") &&
               !employeeInvHtml.Contains("btn-export-pdf"),
            "Inventory page exposed export buttons to Employee.");

        var adminAuditHtml = await admin.GetStringAsync("/AuditLog/Index");
        Assert(adminAuditHtml.Contains("formaction=\"/AuditLog/Export\""),
            "AuditLog page missing export buttons for Admin.");

        // RBAC enforcement on direct export requests
        foreach (var path in new[]
        {
            "/Report/Export?format=xlsx",
            "/Report/Export?format=pdf&kind=Delivery",
            "/Inventory/Export?format=xlsx",
            "/Inventory/ExportMovements?format=pdf&productId=1",
            "/ImportOrder/Export?format=xlsx",
            "/ImportOrder/ExportProductHistory?format=pdf&productId=1",
            "/ExportOrder/Export?format=xlsx",
            "/ExportOrder/ExportDamaged?format=pdf",
            "/AuditLog/Export?format=xlsx"
        })
        {
            Assert((await employee.GetAsync(path)).StatusCode == HttpStatusCode.Forbidden,
                $"Employee was not blocked from direct export endpoint {path}.");
        }

        Assert((await manager.GetAsync("/AuditLog/Export?format=xlsx")).StatusCode == HttpStatusCode.Forbidden,
            "Manager was not blocked from Admin-only AuditLog export.");

        // Valid Excel & PDF downloads via HTTP
        var reportXlsxRes = await manager.GetAsync("/Report/Export?format=xlsx&kind=Movement&fromDate=2026-12-01&toDate=2026-12-31");
        Assert(reportXlsxRes.StatusCode == HttpStatusCode.OK &&
               reportXlsxRes.Content.Headers.ContentType?.MediaType == ExportService.ExcelContentType &&
               reportXlsxRes.Content.Headers.ContentDisposition?.FileName?.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) == true,
            "Manager failed to download valid Movement Excel report.");
        ExportChecks.AssertValidZipMagic(await reportXlsxRes.Content.ReadAsByteArrayAsync());

        var reportPdfRes = await admin.GetAsync("/Report/Export?format=pdf&kind=Delivery");
        Assert(reportPdfRes.StatusCode == HttpStatusCode.OK &&
               reportPdfRes.Content.Headers.ContentType?.MediaType == ExportService.PdfContentType,
            "Admin failed to download valid Delivery PDF report.");
        var deliveryPdfText = ExportChecks.ExtractPdfTextAndAssertMagic(await reportPdfRes.Content.ReadAsByteArrayAsync());
        Assert(deliveryPdfText.Contains("Nước suối đóng chai 500ml"), "HTTP Delivery PDF lost Vietnamese product name.");

        var invPdfRes = await manager.GetAsync("/Inventory/Export?format=pdf&CategoryId=10");
        Assert(invPdfRes.StatusCode == HttpStatusCode.OK &&
               invPdfRes.Content.Headers.ContentType?.MediaType == ExportService.PdfContentType,
            "Manager failed to download Inventory PDF.");
        Assert(ExportChecks.ExtractPdfTextAndAssertMagic(await invPdfRes.Content.ReadAsByteArrayAsync()).Contains("Đồ uống"),
            "HTTP Inventory PDF missing Vietnamese category name.");

        var movXlsxRes = await admin.GetAsync("/Inventory/ExportMovements?format=xlsx&productId=1");
        Assert(movXlsxRes.StatusCode == HttpStatusCode.OK &&
               movXlsxRes.Content.Headers.ContentType?.MediaType == ExportService.ExcelContentType,
            "Admin failed to download StockMovement Excel.");
        ExportChecks.AssertValidZipMagic(await movXlsxRes.Content.ReadAsByteArrayAsync());

        var auditXlsxRes = await admin.GetAsync("/AuditLog/Export?format=xlsx&Module=IMPORT");
        Assert(auditXlsxRes.StatusCode == HttpStatusCode.OK &&
               auditXlsxRes.Content.Headers.ContentType?.MediaType == ExportService.ExcelContentType,
            "Admin failed to download AuditLog Excel.");
        ExportChecks.AssertValidZipMagic(await auditXlsxRes.Content.ReadAsByteArrayAsync());

        // Invalid parameters return 400 with clear Vietnamese error message rendered in HTML
        var badFormatRes = await admin.GetAsync("/Report/Export?format=csv&kind=Movement");
        var badFormatHtml = WebUtility.HtmlDecode(await badFormatRes.Content.ReadAsStringAsync());
        Assert(badFormatRes.StatusCode == HttpStatusCode.BadRequest &&
               badFormatHtml.Contains(ExportService.InvalidFormatMessage),
            "Invalid format did not return 400 with clear error message.");

        var badDatesRes = await manager.GetAsync("/Report/Export?format=xlsx&kind=Movement&fromDate=2026-12-20&toDate=2026-12-01");
        var badDatesHtml = WebUtility.HtmlDecode(await badDatesRes.Content.ReadAsStringAsync());
        Assert(badDatesRes.StatusCode == HttpStatusCode.BadRequest &&
               badDatesHtml.Contains(OrderFilterPolicy.InvalidDateRangeMessage),
            "Reversed report date range did not return 400 with clear error message.");

        var badKindRes = await admin.GetAsync("/Report/Export?format=pdf&kind=UnknownKind");
        var badKindHtml = WebUtility.HtmlDecode(await badKindRes.Content.ReadAsStringAsync());
        Assert(badKindRes.StatusCode == HttpStatusCode.BadRequest &&
               badKindHtml.Contains(ReportService.InvalidFilterMessage),
            "Invalid report kind did not return 400 with clear error message.");

        var badInvFmtRes = await manager.GetAsync("/Inventory/Export?format=doc");
        var badInvFmtHtml = WebUtility.HtmlDecode(await badInvFmtRes.Content.ReadAsStringAsync());
        Assert(badInvFmtRes.StatusCode == HttpStatusCode.BadRequest &&
               badInvFmtHtml.Contains(ExportService.InvalidFormatMessage),
            "Invalid inventory export format did not return 400 with clear error message.");

        var badMovProdRes = await admin.GetAsync("/Inventory/ExportMovements?format=xlsx&productId=0");
        var badMovProdHtml = WebUtility.HtmlDecode(await badMovProdRes.Content.ReadAsStringAsync());
        Assert(badMovProdRes.StatusCode == HttpStatusCode.BadRequest &&
               badMovProdHtml.Contains(ExportService.InvalidProductMessage),
            "Invalid productId on movement export did not return 400 with clear error message.");

        var badAuditFmtRes = await admin.GetAsync("/AuditLog/Export?format=xml");
        var badAuditFmtHtml = WebUtility.HtmlDecode(await badAuditFmtRes.Content.ReadAsStringAsync());
        Assert(badAuditFmtRes.StatusCode == HttpStatusCode.BadRequest &&
               badAuditFmtHtml.Contains(ExportService.InvalidFormatMessage),
            "Invalid audit log export format did not return 400 with clear error message.");

        state.Users.Remove(97);
    });
    await Check("StockTake page uses modal create/detail flows, status tabs, compact actions, and enforces RBAC", async () =>
    {
        var stStore = app.Services.GetRequiredService<CheckStockTakeStore>();
        var initialCreates = stStore.CreateCallCount;

        var adminPage = WebUtility.HtmlDecode(await admin.GetStringAsync("/StockTake/Index"));
        Assert(stStore.CreateCallCount == initialCreates, "Loading /StockTake/Index created a stock take.");
        Assert(!adminPage.Contains("Lập phiếu kiểm kê mới"), "Old inline create card is still rendered on /StockTake/Index.");
        Assert(adminPage.Contains("id=\"openCreateStockTakeBtn\"") && adminPage.Contains("data-open-create-stocktake=\"true\""),
            "Header '+ Tạo phiếu kiểm kê' modal trigger button is missing.");
        Assert(adminPage.Contains("id=\"createStockTakeModal\"") && adminPage.Contains("id=\"stockTakeDetailModal\""),
            "Create or Detail modal shell is missing.");
        Assert(adminPage.Contains("data-status-tab=\"PENDING\"") && adminPage.Contains("Chờ duyệt"),
            "Status quick-filter tabs are missing.");
        Assert(adminPage.Contains("data-table is-compact") && adminPage.Contains("Xem & Duyệt") &&
               adminPage.Contains("data-stocktake-intent=\"approve\"") && adminPage.Contains("data-stocktake-intent=\"reject\""),
            "Admin compact row actions for PENDING approval are missing.");
        Assert(!adminPage.Contains("id=\"stockTakeDetailSection\""),
            "Detail section should not render when no stock take ID is requested.");

        // Read-only preview endpoint returns JSON without creating any draft
        var previewRes = await admin.GetAsync("/StockTake/PreviewProducts?categoryId=1");
        Assert(previewRes.StatusCode == HttpStatusCode.OK && stStore.CreateCallCount == initialCreates,
            "PreviewProducts failed or unexpectedly wrote to store.");
        var previewBody = await previewRes.Content.ReadAsStringAsync();
        Assert(previewBody.Contains("DRK-001"), "PreviewProducts did not return expected active product.");

        // Async Detail partial endpoint: Admin sees Approve/Reject controls; Employee does not
        var adminDetailRes = await admin.GetAsync("/StockTake/Detail/10");
        var adminDetailHtml = WebUtility.HtmlDecode(await adminDetailRes.Content.ReadAsStringAsync());
        Assert(adminDetailRes.StatusCode == HttpStatusCode.OK &&
               adminDetailHtml.Contains("id=\"openApproveStockTakeBtn\"") &&
               adminDetailHtml.Contains("id=\"openRejectStockTakeBtn\"") &&
               adminDetailHtml.Contains("id=\"approveStockTakeDrawer\"") &&
               adminDetailHtml.Contains("id=\"rejectStockTakeDrawer\""),
            "Admin Detail partial is missing Approve/Reject controls.");

        var empPage = WebUtility.HtmlDecode(await employee.GetStringAsync("/StockTake/Index"));
        Assert(!empPage.Contains("Xem & Duyệt") && !empPage.Contains("data-stocktake-intent=\"approve\""),
            "Employee StockTake list exposed Manager/Admin approval actions.");

        var empDetailRes = await employee.GetAsync("/StockTake/Detail/10");
        var empDetailHtml = WebUtility.HtmlDecode(await empDetailRes.Content.ReadAsStringAsync());
        Assert(empDetailRes.StatusCode == HttpStatusCode.OK &&
               !empDetailHtml.Contains("openApproveStockTakeBtn") &&
               !empDetailHtml.Contains("openRejectStockTakeBtn") &&
               empDetailHtml.Contains("stockTakeEmployeePendingNotice"),
            "Employee Detail partial exposed approval controls or missed pending notice.");

        Assert((await Post(employee, "/StockTake/Approve/10", new())).StatusCode == HttpStatusCode.Forbidden,
            "Employee was not blocked from POST /StockTake/Approve.");
        Assert((await Post(employee, "/StockTake/Reject/10", new() { ["reason"] = "test" })).StatusCode == HttpStatusCode.Forbidden,
            "Employee was not blocked from POST /StockTake/Reject.");

        // Direct URL /StockTake/Index/{id} pre-renders inside modal and sets data-auto-open-id
        var directDetailPage = WebUtility.HtmlDecode(await admin.GetStringAsync("/StockTake/Index/10"));
        Assert(directDetailPage.Contains("data-auto-open-id=\"10\"") && directDetailPage.Contains("ST-20261212080001"),
            "Direct /StockTake/Index/10 did not arm detail modal auto-open.");
    });
    await Check("Logout requires antiforgery, revokes session and redirects to Login", async () =>
    {
        Assert((await Post(admin, "/Auth/Logout", new())).StatusCode == HttpStatusCode.BadRequest, "Logout allowed missing CSRF token.");
        var html = await admin.GetStringAsync("/Account/Profile");
        var response = await Post(admin, "/Auth/Logout", new() { ["__RequestVerificationToken"] = Token(html) });
        Assert(response.StatusCode == HttpStatusCode.Found && response.Headers.Location!.ToString().Contains("/Auth/Login"), "Logout did not redirect.");
        Assert((await admin.GetAsync("/User/Index")).StatusCode == HttpStatusCode.Found, "Logout cookie remained valid.");
    });
    Console.WriteLine($"Passed {passed} MVC checks with in-memory repositories; no SQL database was used.");
}
finally { await app.StopAsync(); }

async Task Check(string name, Func<Task> action) { await action(); passed++; Console.WriteLine("PASS: " + name); }
static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
static string NewPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
static string Form(string html, string id) => WebUtility.HtmlDecode(Regex.Match(html,
    "<form\\b(?=[^>]*\\bid=\"" + Regex.Escape(id) + "\")[^>]*>.*?</form>", RegexOptions.Singleline).Value);
static HttpClient Client(string address) => new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(address) };
static Task<HttpResponseMessage> Post(HttpClient client, string path, Dictionary<string, string> fields) => client.PostAsync(path, new FormUrlEncodedContent(fields));
static string Token(string html)
{
    var input = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*>").Value;
    return WebUtility.HtmlDecode(Regex.Match(input, "value=\"([^\"]+)\"").Groups[1].Value);
}
static async Task Login(HttpClient client, string username, string password)
{
    var html = await client.GetStringAsync("/Auth/Login");
    var response = await Post(client, "/Auth/Login", new() { ["__RequestVerificationToken"] = Token(html), ["UsernameOrEmail"] = username, ["Password"] = password });
    var location = response.Headers.Location?.ToString();
    Assert(response.StatusCode == HttpStatusCode.Found && (location == "/" || location?.StartsWith("/Home") == true),
        $"Login failed: HTTP {(int)response.StatusCode}, destination {location}.");
}
static Dictionary<string, string> CreateFields(string token, string password) => new()
{
    ["__RequestVerificationToken"] = token, ["Create.Username"] = "new-user", ["Create.FullName"] = "New user",
    ["Create.Email"] = "new@example.test", ["Create.Password"] = password, ["Create.Role"] = "EMPLOYEE"
};
static CookieValidatePrincipalContext Cookie(IServiceProvider services, LoginResult login, string renewAt)
{
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, login.UserId.ToString()), new Claim(ClaimTypes.Role, login.Role),
        new Claim("sid", login.SessionId), new Claim("renew_after", renewAt),
        new Claim("last_activity", DateTimeOffset.UtcNow.ToString("O")) };
    var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "MvcCookie")),
        new AuthenticationProperties { ExpiresUtc = login.ExpiresAt }, "MvcCookie");
    return new CookieValidatePrincipalContext(new DefaultHttpContext { RequestServices = services },
        new AuthenticationScheme("MvcCookie", "checks", typeof(CookieAuthenticationHandler)), new CookieAuthenticationOptions(), ticket);
}

public sealed class CheckPagesController : Controller
{
    public IActionResult OrderEntry(string kind)
    {
        var products = new List<Product> { new() { Id = 81, Name = "Active tea", Sku = "T", Status = "ACTIVE" },
            new() { Id = 82, Name = "Inactive coca", Sku = "C", Status = "INACTIVE" } };
        ModelState.AddModelError(string.Empty, "Coca đã ngừng kinh doanh");
        return kind == "import"
            ? View("/Views/ImportOrder/Index.cshtml", new ImportOrderPageViewModel
            {
                ActiveProducts = products,
                ActiveSuppliers = [new Supplier { Id = 1, Name = "Supplier", Status = "ACTIVE" }]
            })
            : View("/Views/ExportOrder/Index.cshtml", new ExportOrderPageViewModel { ActiveProducts = products });
    }
    public IActionResult Product(string? invalidModal = null, bool inactive = false)
    {
        var model = new ProductPageViewModel();
        if (inactive) model.Products = [new Product { Id = 43, Sku = "OLD-43", Name = "Reactivate product", Status = "INACTIVE" }];
        if (invalidModal is "create" or "edit")
        {
            model.ActiveModal = invalidModal + "ProductModal";
            ModelState.AddModelError(string.Empty, "SKU already exists.");
            ModelState.AddModelError(invalidModal == "create" ? "Create.CostPrice" : "Edit.CostPrice", "Price cannot be negative.");
        }
        return View("/Views/Product/Index.cshtml", model);
    }
}
sealed class CheckState
{
    public Dictionary<int, User> Users { get; } = new();
    public Dictionary<string, RefreshSession> Sessions { get; } = new();
    public Dictionary<int, Supplier> Suppliers { get; } = new();
    public Dictionary<int, Unit> Units { get; } = new();
    public Dictionary<int, Product> Products { get; } = new();
    public void AddUser(int id, string name, string role, string password, IPasswordHasher<User> hasher)
    {
        var user = new User { Id = id, Username = name, FullName = name, Email = name + "@example.test", Role = role, Status = "ACTIVE", CreatedAt = DateTime.UtcNow };
        user.PasswordHash = hasher.HashPassword(user, password);
        Users[id] = user;
    }
}
sealed class CheckSuppliers(CheckState state) : ISupplierStore
{
    public Task<List<Supplier>> GetAllAsync() => Task.FromResult(state.Suppliers.Values.ToList());
    public Task<Supplier?> GetByIdAsync(int id) =>
        Task.FromResult(state.Suppliers.GetValueOrDefault(id));
    public Task<Supplier> CreateAsync(Supplier supplier)
    {
        supplier.Id = state.Suppliers.Count + 1;
        state.Suppliers[supplier.Id] = supplier;
        return Task.FromResult(supplier);
    }
    public Task SaveChangesAsync() => Task.CompletedTask;
}
sealed class CheckUnits(CheckState state) : IUnitStore
{
    public Task<List<Unit>> GetAllAsync() => Task.FromResult(state.Units.Values.ToList());
    public Task<Unit?> GetByIdAsync(int id) => Task.FromResult(state.Units.GetValueOrDefault(id));
    public Task<bool> NameExistsAsync(string name, int? exceptId = null) =>
        Task.FromResult(state.Units.Values.Any(unit => unit.Id != exceptId &&
            string.Equals(unit.Name, name, StringComparison.OrdinalIgnoreCase)));
    public Task<bool> TryCreateAsync(Unit unit)
    {
        if (state.Units.Values.Any(existing =>
            string.Equals(existing.Name, unit.Name, StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(false);
        unit.Id = state.Units.Count + 1;
        state.Units[unit.Id] = unit;
        return Task.FromResult(true);
    }
    public Task<bool> TrySaveChangesAsync() => Task.FromResult(true);
    public Task SaveChangesAsync() => Task.CompletedTask;
}
sealed class CheckProducts(CheckState state) : IProductStore
{
    public Task<List<Product>> GetAllAsync() => Task.FromResult(state.Products.Values.ToList());
    public Task<List<Product>> GetActiveAsync() => Task.FromResult(state.Products.Values.Where(product => product.Status == "ACTIVE").ToList());
    public Task<Product?> GetByIdAsync(int id) => Task.FromResult(state.Products.GetValueOrDefault(id));
    public Task<Product?> GetActiveByIdAsync(int id) => Task.FromResult(state.Products.GetValueOrDefault(id) is { Status: "ACTIVE" } product ? product : null);
    public Task<Product?> GetForUpdateAsync(int id) => GetByIdAsync(id);
    public Task<bool> SkuOrBarcodeExistsAsync(string sku, string? barcode, int? exceptId = null) =>
        Task.FromResult(state.Products.Values.Any(product => product.Id != exceptId &&
            (product.Sku == sku || (barcode is not null && product.Barcode == barcode))));
    public Task<bool> CategoryIsActiveAsync(int categoryId) => Task.FromResult(true);
    public Task<bool> UnitIsActiveAsync(int unitId) => Task.FromResult(true);
    public Task<bool> DeactivateAsync(int id)
    {
        var product = state.Products.GetValueOrDefault(id);
        if (product is null) return Task.FromResult(false);
        product.Status = "INACTIVE";
        return Task.FromResult(true);
    }
    public Task<bool> ActivateAsync(int id)
    {
        var product = state.Products.GetValueOrDefault(id);
        if (product is null) return Task.FromResult(false);
        product.Status = "ACTIVE";
        return Task.FromResult(true);
    }
    public Task<bool> TryCreateAsync(Product product)
    {
        product.Id = state.Products.Keys.DefaultIfEmpty().Max() + 1;
        state.Products[product.Id] = product;
        return Task.FromResult(true);
    }
    public Task<bool> TrySaveChangesAsync() => Task.FromResult(true);
}
sealed class CheckSessions(CheckState state) : ILoginSessionStore
{
    public Task CreateAsync(RefreshSession session) { lock (state) state.Sessions[session.Id] = session; return Task.CompletedTask; }
    public Task<bool> RenewAsync(string id, int userId, string? role, DateTime expiresAt)
    {
        lock (state)
        {
            if (!Active(id, userId, role)) return Task.FromResult(false);
            state.Sessions[id].ExpiresAt = expiresAt;
            return Task.FromResult(true);
        }
    }
    public Task<bool> IsActiveAsync(string id, int userId, string? role) { lock (state) return Task.FromResult(Active(id, userId, role)); }
    private bool Active(string id, int userId, string? role) => state.Sessions.TryGetValue(id, out var session) && session.UserId == userId &&
        session.RevokedAt is null && session.ExpiresAt > DateTime.UtcNow &&
        state.Users.TryGetValue(userId, out var user) && user.Status == "ACTIVE" && user.Role == role;
    public Task RevokeAsync(string id, int userId) { lock (state) if (state.Sessions.TryGetValue(id, out var session) && session.UserId == userId) session.RevokedAt = DateTime.UtcNow; return Task.CompletedTask; }
}
sealed class CheckUsers(CheckState state) : IUserStore
{
    private static User Copy(User user) => new() { Id = user.Id, Username = user.Username, FullName = user.FullName, Email = user.Email,
        Role = user.Role, Status = user.Status, PasswordHash = user.PasswordHash, CreatedAt = user.CreatedAt };
    public Task<IReadOnlyList<User>> ListAsync() => Task.FromResult<IReadOnlyList<User>>(state.Users.Values.Select(Copy).ToList());
    public Task<User?> FindAsync(string identifier) => Task.FromResult(state.Users.Values.Where(user => user.Username == identifier || user.Email == identifier).Select(Copy).FirstOrDefault());
    public Task<User?> FindByIdAsync(int id) => Task.FromResult(state.Users.TryGetValue(id, out var user) ? Copy(user) : null);
    public async Task<User?> FindActiveByIdAsync(int id) { var user = await FindByIdAsync(id); return user?.Status == "ACTIVE" ? user : null; }
    public Task RecordLoginAsync(User user) { state.Users[user.Id].LastLoginAt = DateTime.UtcNow; return Task.CompletedTask; }
    public Task UpdatePasswordAsync(User user) { state.Users[user.Id].PasswordHash = user.PasswordHash; return Task.CompletedTask; }
    public Task<bool> CreateAsync(User user, int createdBy)
    {
        if (state.Users.Values.Any(item => item.Username == user.Username || item.Email == user.Email)) return Task.FromResult(false);
        user.Id = state.Users.Keys.Max() + 1; user.CreatedAt = DateTime.UtcNow; state.Users[user.Id] = Copy(user); return Task.FromResult(true);
    }
    public Task<bool> UpdateAccountAsync(User user, int updatedBy, bool passwordChanged)
    {
        if (state.Users.Values.Any(item => item.Id != user.Id && (item.Username == user.Username || item.Email == user.Email))) return Task.FromResult(false);
        state.Users[user.Id] = Copy(user); return Task.FromResult(true);
    }
    public Task ResetPasswordAsync(User user, int resetBy) => UpdatePasswordAsync(user);
    public Task<DeactivateUserResult> DeactivateAsync(int id, int by)
    {
        if (!state.Users.TryGetValue(id, out var user)) return Task.FromResult(DeactivateUserResult.NotFound);
        user.Status = "INACTIVE"; foreach (var session in state.Sessions.Values.Where(item => item.UserId == id)) session.RevokedAt = DateTime.UtcNow;
        return Task.FromResult(DeactivateUserResult.Deactivated);
    }
    public Task<ActivateUserResult> ActivateAsync(int id, int by)
    {
        if (!state.Users.TryGetValue(id, out var user)) return Task.FromResult(ActivateUserResult.NotFound);
        user.Status = "ACTIVE"; return Task.FromResult(ActivateUserResult.Activated);
    }
}
sealed class CheckDb : WarehouseDbContext
{
    protected override void OnConfiguring(Microsoft.EntityFrameworkCore.DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseSqlServer("Server=127.0.0.1;Database=WarehouseManagementChecks;Integrated Security=true;TrustServerCertificate=true;");
    public override DatabaseFacade Database => new CheckDatabaseFacade(this);
}
sealed class CheckDatabaseFacade(WarehouseDbContext context) : DatabaseFacade(context)
{
    public override Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IDbContextTransaction>(new CheckTransaction());
}
sealed class CheckTransaction : IDbContextTransaction
{
    public Guid TransactionId { get; } = Guid.NewGuid();
    public void Commit() { }
    public void Rollback() { }
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Dispose() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class ReadOnlyCheckInterceptor : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Database writes are forbidden during this read-only check.");
}

sealed class CheckDashboardStore : IDashboardStore
{
    public Task<List<VLowStockAlert>> GetLowStockAlertsAsync() => Task.FromResult(new List<VLowStockAlert>());
    public Task<List<VImportOrderTotal>> GetImportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive) => Task.FromResult(new List<VImportOrderTotal>());
    public Task<List<VExportOrderTotal>> GetExportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive, bool includeDamagedAndExpired) => Task.FromResult(new List<VExportOrderTotal>());
    public Task<List<VImportOrderTotal>> GetRecentImportOrdersAsync(int take) => Task.FromResult(new List<VImportOrderTotal>());
    public Task<List<VExportOrderTotal>> GetRecentExportOrdersAsync(int take, bool includeDamagedAndExpired) => Task.FromResult(new List<VExportOrderTotal>());
    public Task<DashboardPendingApprovalCounts> GetPendingApprovalCountsAsync() => Task.FromResult(new DashboardPendingApprovalCounts(0, 0, 0, 0));
    public Task<DashboardPersonalTaskCounts> GetPersonalTaskCountsAsync(int userId) => Task.FromResult(new DashboardPersonalTaskCounts(0, 0, 0, 0, 0, 0, 0));
    public Task<DashboardAdminSystemStats> GetAdminSystemStatsAsync(DateTime todayStartGmt7, DateTime tomorrowStartGmt7) => Task.FromResult(new DashboardAdminSystemStats(0, 0, 0, 0, 0, 0, 0, 0));
}
