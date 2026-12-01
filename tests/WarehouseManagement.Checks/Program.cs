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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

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
builder.Services.AddSingleton<IPasswordHasher<User>>(hasher);
builder.Services.AddScoped<WarehouseDbContext, CheckDb>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LoginSessionService>();
builder.Services.AddScoped<LogoutService>();
builder.Services.AddScoped<UserAccountService>();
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
    public void AddUser(int id, string name, string role, string password, IPasswordHasher<User> hasher)
    {
        var user = new User { Id = id, Username = name, FullName = name, Email = name + "@example.test", Role = role, Status = "ACTIVE", CreatedAt = DateTime.UtcNow };
        user.PasswordHash = hasher.HashPassword(user, password);
        Users[id] = user;
    }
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
