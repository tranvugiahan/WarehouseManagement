using System.Security.Claims;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public static class DashboardPolicy
{
    public static readonly TimeSpan Gmt7Offset = TimeSpan.FromHours(7);

    public const int LowStockPreviewLimit = 6;
    public const int ExpiryAlertPreviewLimit = 5;
    public const int RecentActivityPreviewLimit = 8;
    public const int CategorySummaryLimit = 6;

    public static DateTime ToGmt7(DateTimeOffset timestamp)
    {
        var gmt7 = timestamp.ToOffset(Gmt7Offset).DateTime;
        return new DateTime(gmt7.Year, gmt7.Month, gmt7.Day, gmt7.Hour, gmt7.Minute, gmt7.Second, DateTimeKind.Unspecified);
    }

    public static DateOnly TodayGmt7(DateTimeOffset timestamp) =>
        DateOnly.FromDateTime(ToGmt7(timestamp));

    public static (DateOnly MonthStart, DateOnly NextMonthStart) GetMonthRangeGmt7(DateOnly todayGmt7)
    {
        var monthStart = new DateOnly(todayGmt7.Year, todayGmt7.Month, 1);
        return (monthStart, monthStart.AddMonths(1));
    }

    public static (DateTime DayStart, DateTime NextDayStart) GetDayBoundsGmt7(DateOnly dateGmt7) =>
        (dateGmt7.ToDateTime(TimeOnly.MinValue), dateGmt7.AddDays(1).ToDateTime(TimeOnly.MinValue));

    public static bool TryResolveActor(ClaimsPrincipal? user, out int userId, out DashboardRole role)
    {
        userId = 0;
        role = DashboardRole.Employee;

        if (user?.Identity?.IsAuthenticated != true)
            return false;

        if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId) || userId <= 0)
            return false;

        if (user.IsInRole("ADMIN"))
        {
            role = DashboardRole.Admin;
            return true;
        }

        if (user.IsInRole("MANAGER"))
        {
            role = DashboardRole.Manager;
            return true;
        }

        if (user.IsInRole("EMPLOYEE"))
        {
            role = DashboardRole.Employee;
            return true;
        }

        return false;
    }

    public static bool CanViewFinancialMetrics(DashboardRole role) =>
        role is DashboardRole.Admin or DashboardRole.Manager;

    public static bool CanViewDamagedExports(DashboardRole role) =>
        role is DashboardRole.Admin or DashboardRole.Manager;

    public static bool CanApproveOrders(DashboardRole role) =>
        role is DashboardRole.Admin or DashboardRole.Manager;

    public static bool CanViewAdminOverview(DashboardRole role) =>
        role == DashboardRole.Admin;

    public static string GetRoleCode(DashboardRole role) => role switch
    {
        DashboardRole.Admin => "ADMIN",
        DashboardRole.Manager => "MANAGER",
        _ => "EMPLOYEE"
    };

    public static string GetRoleDisplayName(DashboardRole role) => role switch
    {
        DashboardRole.Admin => "Quản trị viên",
        DashboardRole.Manager => "Quản lý kho",
        _ => "Nhân viên kho"
    };

    public static (string Direction, string Label, string Action) GetExportDirectionMeta(string? type)
    {
        var normalized = type?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalized switch
        {
            "DAMAGE" => ("EXPORT_DAMAGE", "Xuất hư hỏng", "Damaged"),
            "EXPIRED" => ("EXPORT_EXPIRED", "Xuất hết hạn", "Damaged"),
            _ => ("EXPORT_DELIVERY", "Xuất giao hàng", "Index")
        };
    }

    public static bool IsDeliveryExport(string? type) =>
        string.Equals(type?.Trim(), "DELIVERY", StringComparison.OrdinalIgnoreCase);

    public static bool IsDamagedOrExpiredExport(string? type)
    {
        var normalized = type?.Trim().ToUpperInvariant();
        return normalized is "DAMAGE" or "EXPIRED";
    }
}
