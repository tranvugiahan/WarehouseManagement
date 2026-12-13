using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

internal static class NotificationChecks
{
    public static async Task RunAsync()
    {
        static ClaimsPrincipal Actor(int id, string role) => new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)], "MvcCookie"));

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new WarehouseDbContext(options);
        var expiry = new CheckExpiryStore();
        var service = new NotificationService(new NotificationRepository(db), new ExpiryAlertService(expiry));
        var employee = Actor(1, "EMPLOYEE");
        Require(await service.GetSummaryAsync(null) is null &&
            await service.GetSummaryAsync(Actor(0, "ADMIN")) is null &&
            await service.GetSummaryAsync(Actor(1, "GUEST")) is null, "Invalid actor can view alerts.");
        Require(await service.GetSummaryAsync(employee) is { TotalCount: 0, Signature: "" }, "Expected empty bell.");

        foreach (var (id, quantity) in new[] { (1, 0), (2, 5), (3, 10), (4, 11), (5, 0) })
        {
            db.Products.Add(new Product { Id = id, Name = "Item", Sku = $"P{id}", MinimumStock = 10,
                Status = id == 5 ? "INACTIVE" : "ACTIVE" });
            db.Inventories.Add(new Inventory { ProductId = id, Quantity = quantity });
        }
        db.ImportOrders.AddRange(
            new ImportOrder { Code = "A", CreatedBy = 1, Status = OrderStatus.Rejected },
            new ImportOrder { Code = "B", CreatedBy = 2, Status = OrderStatus.Rejected },
            new ImportOrder { Code = "C", CreatedBy = 2, Status = OrderStatus.Pending });
        db.ExportOrders.AddRange(
            new ExportOrder { Code = "D", CreatedBy = 1, Status = OrderStatus.Rejected, Type = "DAMAGE" },
            new ExportOrder { Code = "E", CreatedBy = 1, Status = OrderStatus.Pending, Type = "EXPIRED" },
            new ExportOrder { Code = "F", CreatedBy = 2, Status = OrderStatus.Pending, Type = "DELIVERY" });
        db.StockTakes.Add(new StockTake { Code = "G", CreatedBy = 1, Status = OrderStatus.Pending });
        await db.SaveChangesAsync();
        expiry.Rows = [
            new VExpiryAlert { ProductId = 1, DaysToExpiry = -2, CurrentStock = 1 },
            new VExpiryAlert { ProductId = 1, DaysToExpiry = -1, CurrentStock = 1 },
            new VExpiryAlert { ProductId = 2, DaysToExpiry = 0, CurrentStock = 2 }
        ];

        var result = (await service.GetSummaryAsync(employee))!;
        Require(result.TotalCount == 5 && result.CriticalCount == 2 &&
            result.Items.Select(i => (i.Key, i.Count)).SequenceEqual([
                ("low-stock-critical", 2), ("expiry-expired", 1), ("low-stock-warning", 1),
                ("expiry-expiring", 1), ("rejected-import", 1)]), "Incorrect counts, severity order or employee scope.");
        Require(result.Signature == (await service.GetSummaryAsync(employee))!.Signature, "Unstable signature.");
        foreach (var role in new[] { "ADMIN", "MANAGER" })
        {
            var privileged = (await service.GetSummaryAsync(Actor(1, role)))!;
            Require(privileged.Items.Count(i => i.Url.Contains("Status=PENDING")) == 4 &&
                privileged.Items.Any(i => i.Key == "rejected-export-damaged") &&
                privileged.Signature != result.Signature, "Approval alerts missing.");
        }
        Console.WriteLine("PASS: Notification counts, severity, signatures and role restrictions");
    }
}
