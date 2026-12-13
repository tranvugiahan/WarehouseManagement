using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Encodings.Web;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

internal static class StatusHistoryChecks
{
    public static async Task RunAsync()
    {
        await CheckDocumentTypeAndIdIsolationAsync();
        await CheckLifecycleSequenceAndRetentionAsync();
        await CheckEmptyHistoryAndPermissionsAsync();
        await CheckDeniedActionsDoNotCreateStatusHistoryAsync();
        CheckEfCoreSqlTranslationAndSqlScriptDefinitions();
        await CheckControllersAndRazorRenderingAcrossAllThreeScreensAsync();
        Console.WriteLine("PASS: Order status history BE + FE checks (BL20-07, BL20-08)");
    }

    private static ClaimsPrincipal MakeUser(int id, string role) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Role, role),
            new Claim(ClaimTypes.Name, role.ToLowerInvariant())
        ], "test"));

    private static WarehouseDbContext CreateInMemoryDb(string? name = null) =>
        new(new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task CheckDocumentTypeAndIdIsolationAsync()
    {
        await using var db = CreateInMemoryDb();
        db.Users.AddRange(
            new User { Id = 1, Username = "emp1", FullName = "Trần Nhân Viên", Email = "emp1@test.local", PasswordHash = "x", Role = "EMPLOYEE", Status = "ACTIVE" },
            new User { Id = 2, Username = "mgr1", FullName = "Nguyễn Quản Lý", Email = "mgr1@test.local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" },
            new User { Id = 3, Username = "adm1", FullName = "", Email = "adm1@test.local", PasswordHash = "x", Role = "ADMIN", Status = "ACTIVE" }
        );
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 5, Code = "PN-005", SupplierId = 1, CreatedBy = 1,
            ImportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Approved
        });
        db.ExportOrders.Add(new ExportOrder
        {
            Id = 5, Code = "PX-005", Type = "DELIVERY", Destination = "Chi nhánh Q1", CreatedBy = 1,
            ExportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Cancelled
        });
        db.StatusHistories.AddRange(
            new StatusHistory
            {
                Id = 10, DocumentType = "IMPORT_ORDER", DocumentId = 5,
                OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending,
                ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 1, 9, 0, 0)
            },
            new StatusHistory
            {
                Id = 11, DocumentType = "IMPORT_ORDER", DocumentId = 5,
                OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Approved,
                ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 1, 10, 0, 0)
            },
            new StatusHistory
            {
                Id = 20, DocumentType = "EXPORT_ORDER", DocumentId = 5,
                OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending,
                ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 2, 8, 0, 0)
            },
            new StatusHistory
            {
                Id = 21, DocumentType = "EXPORT_ORDER", DocumentId = 5,
                OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Approved,
                ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 2, 9, 0, 0)
            },
            new StatusHistory
            {
                Id = 22, DocumentType = "EXPORT_ORDER", DocumentId = 5,
                OldStatus = OrderStatus.Approved, NewStatus = OrderStatus.Cancelled,
                Reason = "Khách hủy đơn giao", ChangedBy = 3, ChangedAt = new DateTime(2026, 6, 2, 11, 30, 0)
            },
            new StatusHistory
            {
                Id = 30, DocumentType = "STOCK_TAKE", DocumentId = 5,
                OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending,
                Reason = "Không được lẫn vào phiếu nhập/xuất", ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 3, 8, 0, 0)
            }
        );
        await db.SaveChangesAsync();

        var service = new OrderService(new OrderRepository(db));
        var employee = MakeUser(1, "EMPLOYEE");

        var (impResult, impDetails) = await service.GetStatusHistoryDetailsAsync(5, employee, isImport: true);
        Require(impResult == OrderHistoryResult.Found && impDetails is not null, "Import order #5 history was not found.");
        Require(impDetails!.OrderCode == "PN-005" && impDetails.CurrentStatus == OrderStatus.Approved &&
            impDetails.DocumentType == "IMPORT_ORDER" && !impDetails.IsDamaged,
            "Import order #5 header metadata mismatch.");
        Require(impDetails.Items.Select(i => i.Id).SequenceEqual([10, 11]),
            "Import order #5 history leaked non-import records or lost ordering.");
        Require(impDetails.Items[0].ChangedByNavigation?.FullName == "Trần Nhân Viên" &&
            impDetails.Items[1].ChangedByNavigation?.FullName == "Nguyễn Quản Lý",
            "Import order #5 history did not eagerly load actor details.");

        var (expResult, expDetails) = await service.GetStatusHistoryDetailsAsync(5, employee, isImport: false);
        Require(expResult == OrderHistoryResult.Found && expDetails is not null, "Export order #5 history was not found.");
        Require(expDetails!.OrderCode == "PX-005" && expDetails.CurrentStatus == OrderStatus.Cancelled &&
            expDetails.DocumentType == "EXPORT_ORDER" && !expDetails.IsDamaged,
            "Export order #5 header metadata mismatch.");
        Require(expDetails.Items.Select(i => i.Id).SequenceEqual([20, 21, 22]),
            "Export order #5 history leaked non-export records or lost ordering.");
        Require(expDetails.Items[2].Reason == "Khách hủy đơn giao" &&
            expDetails.Items[2].ChangedByNavigation?.Username == "adm1",
            "Export order #5 cancellation reason or actor username missing.");
    }

    private static async Task CheckLifecycleSequenceAndRetentionAsync()
    {
        await using var db = CreateInMemoryDb();
        db.Users.AddRange(
            new User { Id = 1, Username = "staff", FullName = "Nhân viên Kho", Email = "s@t.local", PasswordHash = "x", Role = "EMPLOYEE", Status = "ACTIVE" },
            new User { Id = 2, Username = "boss", FullName = "Trưởng Kho", Email = "b@t.local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" }
        );
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 12, Code = "PN-CYCLE-12", SupplierId = 1, CreatedBy = 1,
            ImportDate = new DateOnly(2026, 6, 5), Status = OrderStatus.Cancelled
        });
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 13, Code = "PN-REOPEN-13", SupplierId = 1, CreatedBy = 1,
            ImportDate = new DateOnly(2026, 6, 6), Status = OrderStatus.Draft
        });

        var sameTime = new DateTime(2026, 6, 5, 10, 0, 0);
        // Add out of order to verify OrderBy(ChangedAt).ThenBy(Id)
        db.StatusHistories.AddRange(
            new StatusHistory { Id = 106, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Approved, NewStatus = OrderStatus.Cancelled, Reason = "Hủy do nhà cung cấp giao thiếu", ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 5, 14, 0, 0) },
            new StatusHistory { Id = 103, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Rejected, NewStatus = OrderStatus.Draft, Reason = null, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 5, 11, 0, 0) },
            new StatusHistory { Id = 101, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, Reason = null, ChangedBy = 1, ChangedAt = sameTime },
            new StatusHistory { Id = 102, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Rejected, Reason = "Sai đơn giá lô hàng", ChangedBy = 2, ChangedAt = sameTime },
            new StatusHistory { Id = 105, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Approved, Reason = null, ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 5, 13, 0, 0) },
            new StatusHistory { Id = 104, DocumentType = "IMPORT_ORDER", DocumentId = 12, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, Reason = null, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 5, 12, 0, 0) },

            // Order 13 was submitted, rejected, and reopened back to DRAFT
            new StatusHistory { Id = 201, DocumentType = "IMPORT_ORDER", DocumentId = 13, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 6, 8, 0, 0) },
            new StatusHistory { Id = 202, DocumentType = "IMPORT_ORDER", DocumentId = 13, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Rejected, Reason = "Thiếu chứng từ", ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 6, 8, 30, 0) },
            new StatusHistory { Id = 203, DocumentType = "IMPORT_ORDER", DocumentId = 13, OldStatus = OrderStatus.Rejected, NewStatus = OrderStatus.Draft, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 6, 9, 0, 0) }
        );
        await db.SaveChangesAsync();

        var repo = new OrderRepository(db);
        var service = new OrderService(repo);
        var manager = MakeUser(2, "MANAGER");

        var (result, details) = await service.GetStatusHistoryDetailsAsync(12, manager, isImport: true);
        Require(result == OrderHistoryResult.Found && details is not null, "Lifecycle order #12 not found.");
        Require(details!.Items.Select(x => x.Id).SequenceEqual([101, 102, 103, 104, 105, 106]),
            "History entries were not ordered chronologically with Id tie-breaking.");
        Require(details.Items.Select(x => (x.OldStatus, x.NewStatus)).SequenceEqual(
            [
                (OrderStatus.Draft, OrderStatus.Pending),
                (OrderStatus.Pending, OrderStatus.Rejected),
                (OrderStatus.Rejected, OrderStatus.Draft),
                (OrderStatus.Draft, OrderStatus.Pending),
                (OrderStatus.Pending, OrderStatus.Approved),
                (OrderStatus.Approved, OrderStatus.Cancelled)
            ]),
            "Full transition chain (including reopen and cancel) did not match.");
        Require(details.Items[1].Reason == "Sai đơn giá lô hàng" &&
            details.Items[5].Reason == "Hủy do nhà cung cấp giao thiếu",
            "Reject and cancel reasons were not preserved.");

        // Reopened order #13 retains prior history and cannot be deleted (BR-17)
        var (reopenResult, reopenDetails) = await service.GetStatusHistoryDetailsAsync(13, manager, isImport: true);
        Require(reopenResult == OrderHistoryResult.Found && reopenDetails is not null &&
            reopenDetails.CurrentStatus == OrderStatus.Draft &&
            reopenDetails.Items.Count == 3 &&
            reopenDetails.Items[1].Reason == "Thiếu chứng từ" &&
            reopenDetails.Items[2].NewStatus == OrderStatus.Draft,
            "Reopened draft order did not preserve full status history.");
    }

    private static async Task CheckEmptyHistoryAndPermissionsAsync()
    {
        await using var db = CreateInMemoryDb();
        db.Users.Add(new User { Id = 2, Username = "mgr", FullName = "Quản Lý", Email = "m@t.local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" });
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 1, Code = "PN-DRAFT", SupplierId = 1, CreatedBy = 1,
            ImportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Draft
        });
        db.ExportOrders.AddRange(
            new ExportOrder { Id = 1, Code = "PX-DELIVERY", Type = "DELIVERY", Destination = "Kho A", CreatedBy = 1, ExportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Draft },
            new ExportOrder { Id = 2, Code = "PH-DAMAGE", Type = "DAMAGE", Reason = "Vỡ", CreatedBy = 2, ExportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Pending },
            new ExportOrder { Id = 3, Code = "PH-EXPIRED", Type = "EXPIRED", Reason = "Hết hạn", CreatedBy = 2, ExportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Draft }
        );
        db.StatusHistories.Add(new StatusHistory
        {
            Id = 50, DocumentType = "EXPORT_ORDER", DocumentId = 2,
            OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 1, 9, 0, 0)
        });
        await db.SaveChangesAsync();

        var service = new OrderService(new OrderRepository(db));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var invalidRole = MakeUser(9, "GUEST");
        var employee = MakeUser(1, "EMPLOYEE");
        var manager = MakeUser(2, "MANAGER");
        var admin = MakeUser(3, "ADMIN");

        // Anonymous and unknown role blocked
        Require((await service.GetStatusHistoryDetailsAsync(1, anonymous, true)).Result == OrderHistoryResult.Forbidden, "Anonymous accessed import history.");
        Require((await service.GetStatusHistoryDetailsAsync(1, invalidRole, false)).Result == OrderHistoryResult.Forbidden, "Unknown role accessed export history.");

        // Valid draft orders with no history return Found + empty list
        var (impEmptyRes, impEmpty) = await service.GetStatusHistoryDetailsAsync(1, employee, true);
        Require(impEmptyRes == OrderHistoryResult.Found && impEmpty is not null && impEmpty.Items.Count == 0 && impEmpty.OrderCode == "PN-DRAFT" && impEmpty.CurrentStatus == OrderStatus.Draft,
            "Valid draft import order without history did not return empty list.");

        var (delEmptyRes, delEmpty) = await service.GetStatusHistoryDetailsAsync(1, employee, false);
        Require(delEmptyRes == OrderHistoryResult.Found && delEmpty is not null && delEmpty.Items.Count == 0 && !delEmpty.IsDamaged,
            "Valid draft delivery order without history did not return empty list.");

        // Employee blocked on DAMAGE and EXPIRED export orders
        var empDamage = await service.GetStatusHistoryDetailsAsync(2, employee, false);
        var empExpired = await service.GetStatusHistoryDetailsAsync(3, employee, false);
        Require(empDamage.Result == OrderHistoryResult.Forbidden && empDamage.Details is null, "Employee accessed DAMAGE order history.");
        Require(empExpired.Result == OrderHistoryResult.Forbidden && empExpired.Details is null, "Employee accessed EXPIRED order history.");

        // Manager and Admin allowed on DAMAGE and EXPIRED
        foreach (var privileged in new[] { manager, admin })
        {
            var (dmgRes, dmgDetails) = await service.GetStatusHistoryDetailsAsync(2, privileged, false);
            Require(dmgRes == OrderHistoryResult.Found && dmgDetails is not null && dmgDetails.IsDamaged && dmgDetails.Items.Count == 1,
                "Privileged user could not access DAMAGE order history.");
            var (expRes, expDetails) = await service.GetStatusHistoryDetailsAsync(3, privileged, false);
            Require(expRes == OrderHistoryResult.Found && expDetails is not null && expDetails.IsDamaged && expDetails.Items.Count == 0,
                "Privileged user could not access EXPIRED order empty history.");
        }

        // Missing or non-positive IDs return NotFound
        Require((await service.GetStatusHistoryDetailsAsync(0, admin, true)).Result == OrderHistoryResult.NotFound, "Id 0 did not return NotFound.");
        Require((await service.GetStatusHistoryDetailsAsync(-3, admin, false)).Result == OrderHistoryResult.NotFound, "Negative Id did not return NotFound.");
        Require((await service.GetStatusHistoryDetailsAsync(999, admin, true)).Result == OrderHistoryResult.NotFound, "Missing import Id did not return NotFound.");
        Require((await service.GetStatusHistoryDetailsAsync(999, admin, false)).Result == OrderHistoryResult.NotFound, "Missing export Id did not return NotFound.");
    }

    private static async Task CheckDeniedActionsDoNotCreateStatusHistoryAsync()
    {
        await using var db = CreateInMemoryDb();
        db.ImportOrders.Add(new ImportOrder
        {
            Id = 1, Code = "PN-1", SupplierId = 1, CreatedBy = 1,
            ImportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Pending
        });
        db.ExportOrders.Add(new ExportOrder
        {
            Id = 1, Code = "PX-1", Type = "DELIVERY", Destination = "Shop", CreatedBy = 1,
            ExportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Approved
        });
        await db.SaveChangesAsync();

        var service = new OrderService(new OrderRepository(db));
        var employee = MakeUser(2, "EMPLOYEE");
        var manager = MakeUser(3, "MANAGER");

        // All these actions must be rejected before writing any StatusHistory row
        Require(await service.ApproveAsync(1, employee, true) == ApproveOrderResult.Forbidden, "Employee approve import not blocked.");
        Require(await service.ApproveAsync(1, employee, false) == ApproveOrderResult.Forbidden, "Employee approve export not blocked.");
        Require(await service.RejectAsync(1, "Lý do", employee, true) == RejectOrderResult.Forbidden, "Employee reject import not blocked.");
        Require(await service.RejectAsync(1, "   ", manager, true) == RejectOrderResult.InvalidReason, "Blank reject reason not blocked.");
        Require(await service.CancelAsync(1, "Lý do", employee, false) == CancelOrderResult.Forbidden, "Employee cancel export not blocked.");
        Require(await service.CancelAsync(1, " ", manager, false) == CancelOrderResult.InvalidReason, "Blank cancel reason not blocked.");
        Require(await service.CancelAsync(0, "Lý do", manager, true) == CancelOrderResult.NotFound, "Missing order cancel not blocked.");
        Require(await service.SubmitAsync(0, employee, true) == SubmitOrderResult.NotFound, "Invalid submit id not blocked.");
        Require(await service.ReopenAsync(0, employee, false) == ReopenOrderResult.NotFound, "Invalid reopen id not blocked.");

        Require(!await db.StatusHistories.AnyAsync(), "Denied/invalid actions unexpectedly created StatusHistory records.");
    }

    private static void CheckEfCoreSqlTranslationAndSqlScriptDefinitions()
    {
        var sqlOptions = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseSqlServer("Server=127.0.0.1;Database=WarehouseManagementChecks;Integrated Security=true;TrustServerCertificate=true;")
            .Options;
        using var db = new WarehouseDbContext(sqlOptions);
        var querySql = db.StatusHistories.AsNoTracking()
            .Include(h => h.ChangedByNavigation)
            .Where(h => h.DocumentType == "IMPORT_ORDER" && h.DocumentId == 5)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .ToQueryString();

        Require(querySql.Contains("[status_history]", StringComparison.OrdinalIgnoreCase) &&
            querySql.Contains("[users]", StringComparison.OrdinalIgnoreCase) &&
            querySql.Contains("[document_type]", StringComparison.OrdinalIgnoreCase) &&
            querySql.Contains("[document_id]", StringComparison.OrdinalIgnoreCase) &&
            querySql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase) &&
            querySql.Contains("[changed_at]", StringComparison.OrdinalIgnoreCase),
            "EF Core StatusHistory query SQL did not include user join, document filters, or chronological ordering.");

        var sqlPath = Path.GetFullPath("warehouse_db_sqlserver.sql");
        Require(File.Exists(sqlPath), "warehouse_db_sqlserver.sql not found.");
        var sqlText = File.ReadAllText(sqlPath);
        string[] requiredSnippets =
        [
            "EXEC dbo.sp_log_status ''IMPORT_ORDER'', @id, ''DRAFT'', ''PENDING'', NULL, @user_id;",
            "EXEC dbo.sp_log_status ''EXPORT_ORDER'', @id, ''DRAFT'', ''PENDING'', NULL, @user_id;",
            "EXEC dbo.sp_log_status ''IMPORT_ORDER'', @id, ''PENDING'', ''APPROVED'', NULL, @user_id;",
            "EXEC dbo.sp_log_status ''EXPORT_ORDER'', @id, ''PENDING'', ''APPROVED'', NULL, @user_id;",
            "EXEC dbo.sp_log_status @doc, @id, ''PENDING'', ''REJECTED'', @reason, @user_id;",
            "EXEC dbo.sp_log_status @doc, @id, ''REJECTED'', ''DRAFT'', NULL, @user_id;",
            "EXEC dbo.sp_log_status @doc, @id, ''APPROVED'', ''CANCELLED'', @reason, @user_id;",
            "CREATE   TRIGGER [dbo].[trg_sh_block] ON [dbo].[status_history]",
            "INSTEAD OF UPDATE, DELETE",
            "50024"
        ];
        foreach (var snippet in requiredSnippets)
            Require(sqlText.Contains(snippet, StringComparison.OrdinalIgnoreCase),
                $"warehouse_db_sqlserver.sql is missing expected status history audit rule: {snippet}");
    }

    private static async Task CheckControllersAndRazorRenderingAcrossAllThreeScreensAsync()
    {
        var dbName = "bl20-mvc-" + Guid.NewGuid().ToString("N");
        await using (var seed = CreateInMemoryDb(dbName))
        {
            seed.Users.AddRange(
                new User { Id = 1, Username = "emp", FullName = "Trần Nhân Viên", Email = "emp@test.local", PasswordHash = "x", Role = "EMPLOYEE", Status = "ACTIVE" },
                new User { Id = 2, Username = "mgr", FullName = "Nguyễn Quản Lý", Email = "mgr@test.local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" },
                new User { Id = 3, Username = "adm", FullName = "Lê Quản Trị", Email = "adm@test.local", PasswordHash = "x", Role = "ADMIN", Status = "ACTIVE" }
            );
            seed.ImportOrders.AddRange(
                new ImportOrder { Id = 10, Code = "PN-101", SupplierId = 1, CreatedBy = 1, ImportDate = new DateOnly(2026, 6, 1), Status = OrderStatus.Cancelled },
                new ImportOrder { Id = 11, Code = "PN-102", SupplierId = 1, CreatedBy = 1, ImportDate = new DateOnly(2026, 6, 2), Status = OrderStatus.Draft }
            );
            seed.ExportOrders.AddRange(
                new ExportOrder { Id = 10, Code = "PX-201", Type = "DELIVERY", Destination = "Chi nhánh Q1", CreatedBy = 1, ExportDate = new DateOnly(2026, 6, 3), Status = OrderStatus.Draft },
                new ExportOrder { Id = 12, Code = "PX-202", Type = "DELIVERY", Destination = "Chi nhánh Q7", CreatedBy = 1, ExportDate = new DateOnly(2026, 6, 4), Status = OrderStatus.Draft },
                new ExportOrder { Id = 20, Code = "PH-301", Type = "DAMAGE", Reason = "Ẩm mốc", CreatedBy = 2, ExportDate = new DateOnly(2026, 6, 5), Status = OrderStatus.Cancelled },
                new ExportOrder { Id = 21, Code = "PH-302", Type = "EXPIRED", Reason = "Hết hạn", CreatedBy = 2, ExportDate = new DateOnly(2026, 6, 6), Status = OrderStatus.Draft }
            );
            seed.StatusHistories.AddRange(
                // Import #10 (same ID as Export #10!)
                new StatusHistory { Id = 1, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 1, 8, 15, 0) },
                new StatusHistory { Id = 2, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Rejected, Reason = "Sai chứng từ nhập", ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 1, 9, 0, 0) },
                new StatusHistory { Id = 3, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Rejected, NewStatus = OrderStatus.Draft, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 1, 9, 30, 0) },
                new StatusHistory { Id = 4, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 1, 10, 0, 0) },
                new StatusHistory { Id = 5, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Approved, ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 1, 11, 0, 0) },
                new StatusHistory { Id = 6, DocumentType = "IMPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Approved, NewStatus = OrderStatus.Cancelled, Reason = "Hủy phiếu do sai lô", ChangedBy = 3, ChangedAt = new DateTime(2026, 6, 1, 15, 45, 0) },

                // Export Delivery #10 (same ID as Import #10!)
                new StatusHistory { Id = 7, DocumentType = "EXPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 3, 10, 0, 0) },
                new StatusHistory { Id = 8, DocumentType = "EXPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Rejected, Reason = "Thiếu xác nhận giao hàng", ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 3, 11, 0, 0) },
                new StatusHistory { Id = 9, DocumentType = "EXPORT_ORDER", DocumentId = 10, OldStatus = OrderStatus.Rejected, NewStatus = OrderStatus.Draft, ChangedBy = 1, ChangedAt = new DateTime(2026, 6, 3, 12, 0, 0) },

                // Export Damage #20
                new StatusHistory { Id = 10, DocumentType = "EXPORT_ORDER", DocumentId = 20, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 2, ChangedAt = new DateTime(2026, 6, 5, 13, 0, 0) },
                new StatusHistory { Id = 11, DocumentType = "EXPORT_ORDER", DocumentId = 20, OldStatus = OrderStatus.Pending, NewStatus = OrderStatus.Approved, ChangedBy = 3, ChangedAt = new DateTime(2026, 6, 5, 14, 0, 0) },
                new StatusHistory { Id = 12, DocumentType = "EXPORT_ORDER", DocumentId = 20, OldStatus = OrderStatus.Approved, NewStatus = OrderStatus.Cancelled, Reason = "Hủy biên bản tiêu hủy trùng", ChangedBy = 3, ChangedAt = new DateTime(2026, 6, 5, 16, 20, 0) }
            );
            await seed.SaveChangesAsync();
        }

        var root = Path.GetFullPath("WarehouseManagement");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ImportOrderController).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(ImportOrderController).Assembly);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication("MvcCookie")
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("MvcCookie", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddScoped(_ => CreateInMemoryDb(dbName));
        builder.Services.AddScoped<ISupplierStore, EmptySupplierStore>();
        builder.Services.AddScoped<IProductStore, EmptyProductStore>();
        builder.Services.AddScoped<SupplierService>();
        builder.Services.AddScoped<ProductService>();
        builder.Services.AddScoped<OrderRepository>();
        builder.Services.AddScoped<IOrderStore>(sp => sp.GetRequiredService<OrderRepository>());
        builder.Services.AddScoped<OrderService>();

        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
        await app.StartAsync();

        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

            async Task<HttpResponseMessage> GetAsAsync(string path, int? userId, string? role)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, path);
                if (userId.HasValue && !string.IsNullOrEmpty(role))
                {
                    req.Headers.Add("X-Test-UserId", userId.Value.ToString());
                    req.Headers.Add("X-Test-Role", role);
                }
                return await client.SendAsync(req);
            }

            // 1. Anonymous blocked on both controllers
            var anonImport = await GetAsAsync("/ImportOrder/StatusHistory/10", null, null);
            var anonExport = await GetAsAsync("/ExportOrder/StatusHistory/10", null, null);
            Require(anonImport.StatusCode == HttpStatusCode.Unauthorized && anonExport.StatusCode == HttpStatusCode.Unauthorized,
                "Anonymous request was not rejected by authentication.");

            // 2. Import screen: Order #10 shows full history, actors, timestamps, reject & cancel reasons
            var imp10Resp = await GetAsAsync("/ImportOrder/StatusHistory/10", 1, "EMPLOYEE");
            Require(imp10Resp.StatusCode == HttpStatusCode.OK &&
                imp10Resp.Headers.CacheControl?.NoStore == true,
                "ImportOrder/StatusHistory/10 did not return 200 with Cache-Control: no-store.");
            var imp10Html = WebUtility.HtmlDecode(await imp10Resp.Content.ReadAsStringAsync());
            Require(imp10Html.Contains("id=\"orderStatusHistoryModal\"") &&
                imp10Html.Contains("class=\"modal-overlay show\"") &&
                imp10Html.Contains("data-order-id=\"10\"") &&
                imp10Html.Contains("PN-101") &&
                imp10Html.Contains("id=\"orderHistoryCurrentStatus\" class=\"status-badge status-cancelled\">Đã hủy</span>") &&
                imp10Html.Contains("Trần Nhân Viên") &&
                imp10Html.Contains("Nguyễn Quản Lý") &&
                imp10Html.Contains("Lê Quản Trị") &&
                imp10Html.Contains("01/06/2026 08:15") &&
                imp10Html.Contains("01/06/2026 15:45") &&
                imp10Html.Contains("Sai chứng từ nhập") &&
                imp10Html.Contains("Hủy phiếu do sai lô") &&
                !imp10Html.Contains("Thiếu xác nhận giao hàng"),
                "ImportOrder/StatusHistory/10 modal did not render complete isolated history.");

            // 3. Switching to another Import order (#11) updates modal to PN-102 with empty state
            var imp11Resp = await GetAsAsync("/ImportOrder/StatusHistory/11", 1, "EMPLOYEE");
            Require(imp11Resp.StatusCode == HttpStatusCode.OK, "ImportOrder/StatusHistory/11 failed.");
            var imp11Html = WebUtility.HtmlDecode(await imp11Resp.Content.ReadAsStringAsync());
            Require(imp11Html.Contains("data-order-id=\"11\"") &&
                imp11Html.Contains("PN-102") &&
                imp11Html.Contains("id=\"orderHistoryCurrentStatus\" class=\"status-badge status-draft\">Nháp</span>") &&
                imp11Html.Contains("Chưa có lịch sử thay đổi trạng thái nào cho phiếu này.") &&
                !imp11Html.Contains("PN-101") &&
                !imp11Html.Contains("Sai chứng từ nhập"),
                "Switching to ImportOrder #11 did not update modal cleanly or show empty state.");

            // 4. Delivery Export screen: same numeric ID #10 renders PX-201 (isolated from PN-101!)
            var exp10Resp = await GetAsAsync("/ExportOrder/StatusHistory/10", 1, "EMPLOYEE");
            Require(exp10Resp.StatusCode == HttpStatusCode.OK, "ExportOrder/StatusHistory/10 failed for EMPLOYEE.");
            var exp10Html = WebUtility.HtmlDecode(await exp10Resp.Content.ReadAsStringAsync());
            Require(exp10Html.Contains("Phiếu Xuất Giao Hàng") &&
                exp10Html.Contains("data-order-id=\"10\"") &&
                exp10Html.Contains("PX-201") &&
                exp10Html.Contains("id=\"orderHistoryCurrentStatus\" class=\"status-badge status-draft\">Nháp</span>") &&
                exp10Html.Contains("Thiếu xác nhận giao hàng") &&
                !exp10Html.Contains("Sai chứng từ nhập"),
                "ExportOrder/StatusHistory/10 did not isolate DELIVERY history from ImportOrder #10.");

            // 5. Switch to Delivery #12 (empty history)
            var exp12Resp = await GetAsAsync("/ExportOrder/StatusHistory/12", 1, "EMPLOYEE");
            Require(exp12Resp.StatusCode == HttpStatusCode.OK, "ExportOrder/StatusHistory/12 failed.");
            var exp12Html = WebUtility.HtmlDecode(await exp12Resp.Content.ReadAsStringAsync());
            Require(exp12Html.Contains("PX-202") &&
                exp12Html.Contains("Chưa có lịch sử thay đổi trạng thái nào cho phiếu này.") &&
                !exp12Html.Contains("Thiếu xác nhận giao hàng"),
                "Switching to ExportOrder #12 did not render empty state cleanly.");

            // 6. Damaged/Expired screen: EMPLOYEE is blocked (403); MANAGER/ADMIN see full history & empty state
            var empDmgResp = await GetAsAsync("/ExportOrder/StatusHistory/20", 1, "EMPLOYEE");
            var empDmgSourceResp = await GetAsAsync("/ExportOrder/StatusHistory/999?source=damaged", 1, "EMPLOYEE");
            Require(empDmgResp.StatusCode == HttpStatusCode.Forbidden && empDmgSourceResp.StatusCode == HttpStatusCode.Forbidden,
                "EMPLOYEE was not blocked with 403 on DAMAGE/EXPIRED status history.");

            var mgrDmg20Resp = await GetAsAsync("/ExportOrder/StatusHistory/20?source=damaged", 2, "MANAGER");
            Require(mgrDmg20Resp.StatusCode == HttpStatusCode.OK, "MANAGER could not view DAMAGE order history.");
            var mgrDmg20Html = WebUtility.HtmlDecode(await mgrDmg20Resp.Content.ReadAsStringAsync());
            Require(mgrDmg20Html.Contains("Xuất Hủy & Hỏng Hàng") &&
                mgrDmg20Html.Contains("PH-301") &&
                mgrDmg20Html.Contains("id=\"orderHistoryCurrentStatus\" class=\"status-badge status-cancelled\">Đã hủy</span>") &&
                mgrDmg20Html.Contains("Lê Quản Trị") &&
                mgrDmg20Html.Contains("Hủy biên bản tiêu hủy trùng"),
                "Damaged screen did not render PH-301 status history accurately.");

            var admExp21Resp = await GetAsAsync("/ExportOrder/StatusHistory/21?source=damaged", 3, "ADMIN");
            Require(admExp21Resp.StatusCode == HttpStatusCode.OK, "ADMIN could not view EXPIRED order empty history.");
            var admExp21Html = WebUtility.HtmlDecode(await admExp21Resp.Content.ReadAsStringAsync());
            Require(admExp21Html.Contains("Xuất Hủy & Hỏng Hàng") &&
                admExp21Html.Contains("PH-302") &&
                admExp21Html.Contains("Chưa có lịch sử thay đổi trạng thái nào cho phiếu này.") &&
                !admExp21Html.Contains("Hủy biên bản tiêu hủy trùng"),
                "Switching to EXPIRED order PH-302 did not render empty state cleanly.");

            // 7. Missing orders return 404 AND render error message inside the history modal on all 3 screens
            var imp404 = await GetAsAsync("/ImportOrder/StatusHistory/9999", 1, "EMPLOYEE");
            var imp404Html = WebUtility.HtmlDecode(await imp404.Content.ReadAsStringAsync());
            Require(imp404.StatusCode == HttpStatusCode.NotFound &&
                imp404Html.Contains("order-history-state is-error") &&
                imp404Html.Contains("role=\"alert\"") &&
                imp404Html.Contains("Không tìm thấy phiếu nhập"),
                "ImportOrder/StatusHistory/9999 did not render 404 modal error state.");

            var exp404 = await GetAsAsync("/ExportOrder/StatusHistory/9999", 1, "EMPLOYEE");
            var exp404Html = WebUtility.HtmlDecode(await exp404.Content.ReadAsStringAsync());
            Require(exp404.StatusCode == HttpStatusCode.NotFound &&
                exp404Html.Contains("Phiếu Xuất Giao Hàng") &&
                exp404Html.Contains("order-history-state is-error") &&
                exp404Html.Contains("Không tìm thấy phiếu xuất"),
                "ExportOrder/StatusHistory/9999 did not render 404 modal error state on Delivery screen.");

            var dmg404 = await GetAsAsync("/ExportOrder/StatusHistory/9999?source=damaged", 2, "MANAGER");
            var dmg404Html = WebUtility.HtmlDecode(await dmg404.Content.ReadAsStringAsync());
            Require(dmg404.StatusCode == HttpStatusCode.NotFound &&
                dmg404Html.Contains("Xuất Hủy & Hỏng Hàng") &&
                dmg404Html.Contains("order-history-state is-error") &&
                dmg404Html.Contains("Không tìm thấy phiếu xuất hủy/hết hạn"),
                "ExportOrder/StatusHistory/9999?source=damaged did not render 404 modal error state on Damaged screen.");

            // 8. Verify chronological row order rendered in HTML matches [1..6]
            var renderedIds = Regex.Matches(imp10Html, "data-history-id=\"(\\d+)\"")
                .Select(m => int.Parse(m.Groups[1].Value))
                .ToArray();
            Require(renderedIds.SequenceEqual([1, 2, 3, 4, 5, 6]),
                $"Rendered HTML status history rows were out of chronological order: [{string.Join(",", renderedIds)}].");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class HeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-UserId", out var uid) ||
                !Request.Headers.TryGetValue("X-Test-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, uid.ToString()),
                new Claim(ClaimTypes.Role, role.ToString()),
                new Claim(ClaimTypes.Name, role.ToString())
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
    }

    private sealed class EmptySupplierStore : ISupplierStore
    {
        public Task<List<Supplier>> GetAllAsync() => Task.FromResult<List<Supplier>>([]);
        public Task<Supplier?> GetByIdAsync(int id) => Task.FromResult<Supplier?>(null);
        public Task<Supplier> CreateAsync(Supplier supplier) => throw new NotImplementedException();
        public Task SaveChangesAsync() => Task.CompletedTask;
    }

    private sealed class EmptyProductStore : IProductStore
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
