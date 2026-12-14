using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews(options => options.Filters.Add<NotificationChangeFilter>());
builder.Services.AddProblemDetails();
builder.Services.AddOptions<SessionTimeoutOptions>()
    .Bind(builder.Configuration.GetSection(SessionTimeoutOptions.SectionName))
    .Validate(options => options.IdleMinutes > 0, "SessionTimeout:IdleMinutes must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<DatabaseBackupOptions>, DatabaseBackupOptionsValidator>();
builder.Services.AddOptions<DatabaseBackupOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseBackupOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IDatabaseBackupExecutor, SqlDatabaseBackupExecutor>();
builder.Services.AddSingleton<DatabaseBackupService>();
builder.Services.AddHostedService<DatabaseBackupHostedService>();
builder.Services.AddAuthentication("MvcCookie")
    .AddCookie("MvcCookie", options =>
    {
        options.LoginPath = "/Auth/Login";
        options.ExpireTimeSpan = LoginSessionService.Lifetime;
        options.SlidingExpiration = false;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.IsEssential = true;
        options.EventsType = typeof(MvcCookieEvents);
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<IUserStore, UserStore>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<UserAccountService>();
builder.Services.AddScoped<CategoryRepository>();
builder.Services.AddScoped<ICategoryStore>(sp => sp.GetRequiredService<CategoryRepository>());
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<IProductStore, ProductRepository>();
builder.Services.AddScoped<ProductService>();
builder.Services.Configure<ExpiryAlertOptions>(
    builder.Configuration.GetSection(ExpiryAlertOptions.SectionName));
builder.Services.AddScoped<IExpiryAlertStore, ExpiryAlertRepository>();
builder.Services.AddScoped<ExpiryAlertService>();
builder.Services.AddScoped<INotificationStore, NotificationRepository>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddSingleton<INotificationBroadcaster, NotificationBroadcaster>();
builder.Services.AddScoped<IInventoryStore, InventoryRepository>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<IOrderStore, OrderRepository>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ISupplierStore, SupplierRepository>();
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<IUnitStore, UnitRepository>();
builder.Services.AddScoped<UnitService>();
builder.Services.AddScoped<ILoginSessionStore, LoginSessionStore>();
builder.Services.AddScoped<LoginSessionService>();
builder.Services.AddScoped<MvcCookieEvents>();
builder.Services.AddScoped<LogoutService>();
builder.Services.AddScoped<IAuditLogStore, AuditLogRepository>();
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddScoped<IStockTakeStore, StockTakeRepository>();
builder.Services.AddScoped<StockTakeService>();
builder.Services.AddScoped<IDashboardStore, DashboardRepository>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<IReportStore, ReportRepository>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddSingleton<ExportFileBuilder>();
builder.Services.AddScoped<ExportService>();

var connectionString = builder.Configuration.GetConnectionString("WarehouseDb")
    ?? throw new InvalidOperationException("Chưa cấu hình ConnectionStrings:WarehouseDb.");
builder.Services.AddDbContext<WarehouseDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddScoped(typeof(CatalogRepository<>), typeof(CatalogRepository<>));
builder.Services.AddScoped(typeof(CatalogService<>), typeof(CatalogService<>));

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseSecurityResponseHeaders();
app.UseAuthorization();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
app.Run();
