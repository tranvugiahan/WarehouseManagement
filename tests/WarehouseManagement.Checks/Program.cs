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
using WarehouseManagement.Controllers;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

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
builder.Services.AddSingleton<IPasswordHasher<User>>(hasher);
builder.Services.AddScoped<WarehouseDbContext, CheckDb>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LoginSessionService>();
builder.Services.AddScoped<LogoutService>();
builder.Services.AddScoped<UserAccountService>();
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<UnitService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddScoped<OrderService>();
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
    await Check("Order updates reject nonpositive detail quantities before storage", async () =>
    {
        var service = new OrderService(null!);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "EMPLOYEE")
        }, "test"));
        var import = new UpdateImportOrderRequest { SupplierId = 1, ImportDate = DateOnly.FromDateTime(DateTime.Today), Details = [new() { Id = 1, Quantity = 0 }] };
        var export = new UpdateExportOrderRequest { ExportDate = DateOnly.FromDateTime(DateTime.Today), Details = [new() { Id = 1, Quantity = -1 }] };
        Assert(await service.UpdateImportAsync(1, import, user) == UpdateOrderResult.Invalid, "Import accepted zero quantity.");
        Assert(await service.UpdateExportAsync(1, export, user) == UpdateOrderResult.Invalid, "Export accepted negative quantity.");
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
        Assert(response.StatusCode == HttpStatusCode.BadRequest,
            "Supplier create accepted invalid name, email or status.");
        Assert(state.Suppliers.Count == 0, "Invalid supplier was saved.");
        response = await Post(admin, "/Supplier/Create", new()
        {
            ["__RequestVerificationToken"] = Token(html),
            ["Create.Name"] = "Missing status"
        });
        Assert(response.StatusCode == HttpStatusCode.BadRequest && state.Suppliers.Count == 0,
            "Supplier create accepted missing status.");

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
        new Claim("sid", login.SessionId), new Claim("renew_after", renewAt) };
    var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "MvcCookie")),
        new AuthenticationProperties { ExpiresUtc = login.ExpiresAt }, "MvcCookie");
    return new CookieValidatePrincipalContext(new DefaultHttpContext { RequestServices = services },
        new AuthenticationScheme("MvcCookie", "checks", typeof(CookieAuthenticationHandler)), new CookieAuthenticationOptions(), ticket);
}

public sealed class CheckPagesController : Controller
{
    public IActionResult Product(string? invalidModal = null)
    {
        var model = new ProductPageViewModel();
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
