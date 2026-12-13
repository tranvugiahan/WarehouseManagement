using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

internal static class ExpiryChecks
{
    public static async Task RunAsync()
    {
        await CheckDefaultBoundariesAndFiltersAsync();
        await CheckConfigurableThresholdAndReloadAsync();
        await CheckRepositoryEligibilityAndDynamicThresholdAsync();
        CheckRelationalSqlTranslation();
        Console.WriteLine("PASS: Expiry alert threshold configuration and eligibility checks (BL37-02)");
    }

    private static async Task CheckDefaultBoundariesAndFiltersAsync()
    {
        var today = new DateOnly(2026, 12, 12);
        var rows = new List<VExpiryAlert>();
        foreach (var (id, days) in new[] { (1, -1), (1, 0), (2, 7), (3, 8), (4, 30), (5, 31) })
        {
            rows.Add(new VExpiryAlert
            {
                ProductId = id,
                ImportDetailId = rows.Count + 1,
                Sku = $"SKU-{id}",
                ProductName = $"SP {id}",
                ImportCode = $"PN-{id}",
                ExpiryDate = today.AddDays(days),
                DaysToExpiry = days,
                CurrentStock = 10
            });
        }

        // Zero-stock and null DaysToExpiry rows must be ignored defensively by service
        rows.Add(new VExpiryAlert
        {
            ProductId = 99,
            ImportDetailId = 99,
            Sku = "ZERO-01",
            ProductName = "Hết tồn",
            ImportCode = "PN-99",
            ExpiryDate = today.AddDays(-2),
            DaysToExpiry = -2,
            CurrentStock = 0
        });
        rows.Add(new VExpiryAlert
        {
            ProductId = 100,
            ImportDetailId = 100,
            Sku = "NULL-01",
            ProductName = "Không HSD",
            ImportCode = "PN-100",
            ExpiryDate = null,
            DaysToExpiry = null,
            CurrentStock = 5
        });

        var store = new FakeStore(rows);
        var service = new ExpiryAlertService(store);
        var result = await service.GetSummaryAsync();

        if (store.LastRequestedThreshold != 30 ||
            result.WarningThresholdDays != 30 ||
            result.UrgentThresholdDays != 7 ||
            result.ExpiredProductCount != 1 ||
            result.ExpiringProductCount != 4 ||
            result.ExpiredAlertCount != 1 ||
            result.ExpiringAlertCount != 4 ||
            result.ExpiredAlerts.Count != 1 ||
            result.ExpiringSoonAlerts.Count != 4 ||
            result.Alerts.Count != 5 ||
            !result.Alerts[0].IsExpired ||
            result.Alerts[0].Level != ExpiryAlertLevel.Expired ||
            result.Alerts[1].IsExpired ||
            result.Alerts[1].Level != ExpiryAlertLevel.ExpiringSoon ||
            result.Alerts[1].Status != ExpiryAlertStatus.Today ||
            result.Alerts[2].Status != ExpiryAlertStatus.Urgent ||
            result.Alerts[3].Status != ExpiryAlertStatus.Soon)
            throw new Exception("Expiry alert boundaries, levels, or distinct product counts are incorrect.");

        var expired = await service.GetPageAsync("expired");
        var expiring = await service.GetPageAsync("expiring");
        var urgent = await service.GetPageAsync("urgent");
        var soon = await service.GetPageAsync("soon");
        var invalid = await service.GetPageAsync("unknown");

        if (expired.Alerts.Count != 1 ||
            expiring.Alerts.Count != 4 ||
            urgent.Alerts.Count != 2 ||
            soon.Alerts.Count != 2 ||
            invalid.Alerts.Count != 5 ||
            invalid.Filter != "all" ||
            urgent.Alerts[0].Source.DaysToExpiry != 0 ||
            expired.WarningThresholdDays != 30 ||
            expired.ExpiredProductCount != 1 ||
            expired.ExpiringProductCount != 4)
            throw new Exception("Expiry GET filters must select the correct day boundaries and normalize invalid filters.");
    }

    private static async Task CheckConfigurableThresholdAndReloadAsync()
    {
        var today = new DateOnly(2026, 12, 12);
        var rows = new[] { -2, 0, 5, 10, 20, 45, 60 }.Select((days, i) => new VExpiryAlert
        {
            ProductId = i + 1,
            ImportDetailId = i + 1,
            Sku = $"CFG-{i}",
            ProductName = $"Configured {i}",
            ImportCode = $"PN-CFG-{i}",
            ExpiryDate = today.AddDays(days),
            DaysToExpiry = days,
            CurrentStock = 15
        }).ToList();

        // Narrow threshold (10 days): includes -2, 0, 5, 10 (4 alerts)
        var narrowStore = new FakeStore(rows);
        var narrow = await new ExpiryAlertService(narrowStore, new ExpiryAlertOptions { WarningThresholdDays = 10, UrgentThresholdDays = 5 }).GetSummaryAsync();
        if (narrowStore.LastRequestedThreshold != 10 || narrow.WarningThresholdDays != 10 || narrow.UrgentThresholdDays != 5 ||
            narrow.Alerts.Count != 4 || narrow.ExpiredProductCount != 1 || narrow.ExpiringProductCount != 3)
            throw new Exception("Narrow configured threshold did not narrow alert scope.");

        // Expanded threshold (45 days): includes -2, 0, 5, 10, 20, 45 (6 alerts)
        var wideStore = new FakeStore(rows);
        var wide = await new ExpiryAlertService(wideStore, new ExpiryAlertOptions { WarningThresholdDays = 45 }).GetSummaryAsync();
        if (wideStore.LastRequestedThreshold != 45 || wide.WarningThresholdDays != 45 || wide.Alerts.Count != 6 ||
            wide.ExpiringProductCount != 5)
            throw new Exception("Expanded configured threshold did not include items beyond 30 days.");

        // WarningThresholdDays smaller than UrgentThresholdDays clamps urgent and hides soon bucket
        var clamped = await new ExpiryAlertService(new FakeStore(rows), new ExpiryAlertOptions { WarningThresholdDays = 5, UrgentThresholdDays = 7 }).GetPageAsync("all");
        if (clamped.WarningThresholdDays != 5 || clamped.UrgentThresholdDays != 5 || clamped.HasSoonBucket ||
            clamped.Alerts.Count != 3 || clamped.Alerts.Any(a => a.Status == ExpiryAlertStatus.Soon))
            throw new Exception("Warning threshold smaller than urgent threshold did not clamp cleanly.");

        // WarningThresholdDays = 0 includes only expired (< 0) and today (0)
        var zeroDay = await new ExpiryAlertService(new FakeStore(rows), new ExpiryAlertOptions { WarningThresholdDays = 0 }).GetSummaryAsync();
        if (zeroDay.WarningThresholdDays != 0 || zeroDay.UrgentThresholdDays != 0 ||
            zeroDay.Alerts.Count != 2 || zeroDay.ExpiredProductCount != 1 || zeroDay.ExpiringProductCount != 1)
            throw new Exception("Zero-day warning threshold did not include only expired and today items.");

        // Invalid negative config safely falls back to default (30/7)
        var fallback = await new ExpiryAlertService(new FakeStore(rows), new ExpiryAlertOptions { WarningThresholdDays = -10, UrgentThresholdDays = -3 }).GetSummaryAsync();
        if (fallback.WarningThresholdDays != 30 || fallback.UrgentThresholdDays != 7 || fallback.Alerts.Count != 5)
            throw new Exception("Negative threshold configuration did not fall back to default values.");

        // IConfiguration + IOptionsMonitor reload dynamically changes alert scope
        var configValues = new Dictionary<string, string?> { ["ExpiryAlerts:WarningThresholdDays"] = "10", ["ExpiryAlerts:UrgentThresholdDays"] = "5" };
        var config = new ConfigurationBuilder().AddInMemoryCollection(configValues).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.Configure<ExpiryAlertOptions>(config.GetSection(ExpiryAlertOptions.SectionName));
        services.AddSingleton<IExpiryAlertStore>(new FakeStore(rows));
        services.AddScoped<ExpiryAlertService>();
        using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var first = await scope.ServiceProvider.GetRequiredService<ExpiryAlertService>().GetSummaryAsync();
            if (first.WarningThresholdDays != 10 || first.Alerts.Count != 4)
                throw new Exception("IOptionsMonitor did not bind initial configured threshold.");
        }

        config["ExpiryAlerts:WarningThresholdDays"] = "45";
        config.Reload();

        using (var scope = provider.CreateScope())
        {
            var second = await scope.ServiceProvider.GetRequiredService<ExpiryAlertService>().GetSummaryAsync();
            if (second.WarningThresholdDays != 45 || second.Alerts.Count != 6)
                throw new Exception("Reloading configuration did not update ExpiryAlertService scope.");
        }
    }

    private static async Task CheckRepositoryEligibilityAndDynamicThresholdAsync()
    {
        var today = new DateOnly(2026, 12, 12);
        var dbOptions = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new WarehouseDbContext(dbOptions);

        db.Products.AddRange(
            new Product { Id = 1, Sku = "MILK-01", Name = "Sữa tươi", HasExpiry = true, Status = "ACTIVE" },
            new Product { Id = 2, Sku = "MILK-02", Name = "Sữa chua (hết tồn)", HasExpiry = true, Status = "ACTIVE" },
            new Product { Id = 3, Sku = "CUP-01", Name = "Ly nhựa (không HSD)", HasExpiry = false, Status = "ACTIVE" },
            new Product { Id = 4, Sku = "DISC-01", Name = "Bánh ngừng KD còn tồn", HasExpiry = true, Status = "INACTIVE" }
        );
        db.Inventories.AddRange(
            new Inventory { ProductId = 1, Quantity = 42 },
            new Inventory { ProductId = 2, Quantity = 0 },
            new Inventory { ProductId = 3, Quantity = 100 },
            new Inventory { ProductId = 4, Quantity = 5 }
        );
        db.ImportOrders.AddRange(
            new ImportOrder { Id = 10, Code = "PN-APPROVED", ImportDate = today.AddDays(-10), Status = OrderStatus.Approved },
            new ImportOrder { Id = 11, Code = "PN-DRAFT", ImportDate = today.AddDays(-5), Status = OrderStatus.Draft },
            new ImportOrder { Id = 12, Code = "PN-PENDING", ImportDate = today.AddDays(-5), Status = OrderStatus.Pending },
            new ImportOrder { Id = 13, Code = "PN-REJECTED", ImportDate = today.AddDays(-5), Status = OrderStatus.Rejected },
            new ImportOrder { Id = 14, Code = "PN-CANCELLED", ImportDate = today.AddDays(-5), Status = OrderStatus.Cancelled }
        );
        db.ImportOrderDetails.AddRange(
            // Eligible: approved + has_expiry + stock > 0
            new ImportOrderDetail { Id = 101, ImportOrderId = 10, ProductId = 1, Quantity = 12, ExpiryDate = today.AddDays(-3) }, // Expired
            new ImportOrderDetail { Id = 102, ImportOrderId = 10, ProductId = 1, Quantity = 30, ExpiryDate = today.AddDays(12) }, // Expiring at 12 days
            new ImportOrderDetail { Id = 103, ImportOrderId = 10, ProductId = 1, Quantity = 20, ExpiryDate = today.AddDays(40) }, // Only within 45-day threshold
            new ImportOrderDetail { Id = 104, ImportOrderId = 10, ProductId = 4, Quantity = 5, ExpiryDate = today.AddDays(4) },   // Discontinued with stock > 0 -> still alerts
            // Excluded: approved + has_expiry but ExpiryDate is null
            new ImportOrderDetail { Id = 105, ImportOrderId = 10, ProductId = 1, Quantity = 5, ExpiryDate = null },
            // Excluded: out of stock (Inventory.Quantity == 0)
            new ImportOrderDetail { Id = 106, ImportOrderId = 10, ProductId = 2, Quantity = 10, ExpiryDate = today.AddDays(2) },
            // Excluded: HasExpiry == false even if ExpiryDate set and stock > 0
            new ImportOrderDetail { Id = 107, ImportOrderId = 10, ProductId = 3, Quantity = 10, ExpiryDate = today.AddDays(2) },
            // Excluded: unapproved import orders (DRAFT, PENDING, REJECTED, CANCELLED)
            new ImportOrderDetail { Id = 108, ImportOrderId = 11, ProductId = 1, Quantity = 10, ExpiryDate = today.AddDays(1) },
            new ImportOrderDetail { Id = 109, ImportOrderId = 12, ProductId = 1, Quantity = 10, ExpiryDate = today.AddDays(1) },
            new ImportOrderDetail { Id = 110, ImportOrderId = 13, ProductId = 1, Quantity = 10, ExpiryDate = today.AddDays(1) },
            new ImportOrderDetail { Id = 111, ImportOrderId = 14, ProductId = 1, Quantity = 10, ExpiryDate = today.AddDays(1) }
        );
        await db.SaveChangesAsync();

        var repo = new ExpiryAlertRepository(db, () => today);

        // Threshold = 15 days -> details 101 (-3d), 104 (4d), 102 (12d)
        var summary15 = await new ExpiryAlertService(repo, new ExpiryAlertOptions { WarningThresholdDays = 15 }).GetSummaryAsync();
        if (summary15.Alerts.Count != 3 ||
            !summary15.Alerts.Select(a => a.Source.ImportDetailId).SequenceEqual(new[] { 101, 104, 102 }) ||
            summary15.ExpiredProductCount != 1 ||
            summary15.ExpiringProductCount != 2 ||
            summary15.Alerts[0].Source.CurrentStock != 42 ||
            summary15.Alerts[2].Source.CurrentStock != 42)
            throw new Exception("Repository/service failed eligibility rules or product total stock mapping at 15-day threshold.");

        // Threshold = 45 days -> adds detail 103 (40d), still excludes unapproved/no-expiry/zero-stock
        var summary45 = await new ExpiryAlertService(repo, new ExpiryAlertOptions { WarningThresholdDays = 45 }).GetSummaryAsync();
        if (summary45.Alerts.Count != 4 ||
            !summary45.Alerts.Select(a => a.Source.ImportDetailId).SequenceEqual(new[] { 101, 104, 102, 103 }) ||
            summary45.ExpiredProductCount != 1 ||
            summary45.ExpiringProductCount != 2)
            throw new Exception("Raising threshold to 45 days did not include 40-day import line or violated eligibility rules.");

        // Threshold = 3 days -> excludes 104 (4d), 102 (12d), 103 (40d); keeps only 101 (-3d)
        var summary3 = await new ExpiryAlertService(repo, new ExpiryAlertOptions { WarningThresholdDays = 3 }).GetSummaryAsync();
        if (summary3.Alerts.Count != 1 || summary3.Alerts[0].Source.ImportDetailId != 101 ||
            summary3.ExpiredProductCount != 1 || summary3.ExpiringProductCount != 0)
            throw new Exception("Lowering threshold to 3 days did not exclude items beyond 3 days.");
    }

    private static void CheckRelationalSqlTranslation()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlServer("Server=127.0.0.1;Database=WarehouseManagementChecks;Integrated Security=true;TrustServerCertificate=true;")
            .Options;
        using var db = new WarehouseDbContext(options);

        var sql = new ExpiryAlertRepository(db).BuildRelationalQuery(14).ToQueryString();
        if (!sql.Contains("v_expiry_alerts", StringComparison.OrdinalIgnoreCase) ||
            !sql.Contains("days_to_expiry", StringComparison.OrdinalIgnoreCase) ||
            !sql.Contains("current_stock", StringComparison.OrdinalIgnoreCase) ||
            !sql.Contains("expiry_date", StringComparison.OrdinalIgnoreCase) ||
            !sql.Contains("14", StringComparison.Ordinal))
            throw new Exception("EF Core expiry alert SQL translation is missing expected view, columns, or configured threshold.");
    }

    private sealed class FakeStore(List<VExpiryAlert> rows) : IExpiryAlertStore
    {
        public int? LastRequestedThreshold { get; private set; }

        public Task<List<VExpiryAlert>> GetAlertsAsync(int warningThresholdDays)
        {
            LastRequestedThreshold = warningThresholdDays;
            return Task.FromResult(rows);
        }
    }
}
