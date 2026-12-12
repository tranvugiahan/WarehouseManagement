using System.Globalization;
using System.Text.Json;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public static class AuditLogPolicy
{
    public static readonly TimeSpan Gmt7Offset = TimeSpan.FromHours(7);

    public const string InvalidDateRangeMessage = "Từ ngày không được lớn hơn đến ngày.";

    public const string InvalidFilterMessage =
        "Điều kiện lọc Audit Log không hợp lệ. Vui lòng kiểm tra lại người dùng, khoảng thời gian hoặc phân trang.";

    public static readonly int[] AllowedPageSizes = [10, 20, 50, 100];

    public static readonly IReadOnlyList<AuditLogModuleOption> DefaultModules =
    [
        new("AUTH", "Xác thực (Đăng nhập / Đăng xuất)"),
        new("IMPORT", "Nhập kho"),
        new("EXPORT", "Xuất kho"),
        new("STOCKTAKE", "Kiểm kê & Điều chỉnh tồn"),
        new("USER", "Quản lý tài khoản")
    ];

    public static DateTime NowGmt7()
    {
        var gmt7 = DateTimeOffset.UtcNow.ToOffset(Gmt7Offset).DateTime;
        return new DateTime(gmt7.Year, gmt7.Month, gmt7.Day, gmt7.Hour, gmt7.Minute, gmt7.Second, DateTimeKind.Unspecified);
    }

    public static DateOnly TodayGmt7() => DateOnly.FromDateTime(NowGmt7());

    public static string NormalizeModuleKey(string? module)
    {
        var normalized = module?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalized switch
        {
            "" => string.Empty,
            "IMPORT" or "IMPORT_ORDER" => "IMPORT",
            "EXPORT" or "EXPORT_ORDER" => "EXPORT",
            "STOCKTAKE" or "STOCK_TAKE" => "STOCKTAKE",
            _ => normalized
        };
    }

    public static string[] GetMatchingRawModules(string? module)
    {
        var canonical = NormalizeModuleKey(module);
        return canonical switch
        {
            "" => [],
            "IMPORT" => ["IMPORT", "IMPORT_ORDER"],
            "EXPORT" => ["EXPORT", "EXPORT_ORDER"],
            "STOCKTAKE" => ["STOCKTAKE", "STOCK_TAKE"],
            _ => [canonical]
        };
    }

    public static (string CanonicalKey, string Label, string BadgeClass) GetModuleDisplay(string? rawModule)
    {
        var canonical = NormalizeModuleKey(rawModule);
        return canonical switch
        {
            "AUTH" => ("AUTH", "Xác thực", "audit-module-auth"),
            "IMPORT" => ("IMPORT", "Nhập kho", "audit-module-import"),
            "EXPORT" => ("EXPORT", "Xuất kho", "audit-module-export"),
            "STOCKTAKE" => ("STOCKTAKE", "Kiểm kê & Điều chỉnh tồn", "audit-module-stocktake"),
            "USER" => ("USER", "Quản lý tài khoản", "audit-module-user"),
            "" => (string.Empty, "Khác", "audit-module-other"),
            _ => (canonical, canonical, "audit-module-other")
        };
    }

    public static (string Label, string BadgeClass) GetActionDisplay(string? action, string canonicalModule)
    {
        var normalized = action?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalized switch
        {
            "LOGIN" => ("Đăng nhập", "audit-action-info"),
            "LOGOUT" => ("Đăng xuất", "audit-action-neutral"),
            "CHANGE_PASSWORD" => ("Đổi mật khẩu", "audit-action-warning"),
            "INITIALIZE_ADMIN" => ("Khởi tạo tài khoản quản trị", "audit-action-info"),
            "CREATE_USER" => ("Tạo tài khoản", "audit-action-success"),
            "UPDATE_USER" => ("Cập nhật tài khoản", "audit-action-info"),
            "RESET_PASSWORD" => ("Đặt lại mật khẩu", "audit-action-warning"),
            "ACTIVATE_USER" => ("Kích hoạt tài khoản", "audit-action-success"),
            "DEACTIVATE_USER" => ("Vô hiệu hóa tài khoản", "audit-action-danger"),
            "CREATE" => canonicalModule switch
            {
                "IMPORT" => ("Tạo phiếu nhập", "audit-action-info"),
                "EXPORT" => ("Tạo phiếu xuất", "audit-action-info"),
                "STOCKTAKE" => ("Tạo phiếu kiểm kê", "audit-action-info"),
                _ => ("Tạo mới", "audit-action-info")
            },
            "COPY" => ("Sao chép phiếu", "audit-action-info"),
            "UPDATE" => ("Cập nhật phiếu nháp", "audit-action-info"),
            "DELETE_DRAFT" => ("Xóa phiếu nháp", "audit-action-danger"),
            "SUBMIT" => ("Gửi duyệt", "audit-action-warning"),
            "APPROVE" => ("Duyệt phiếu", "audit-action-success"),
            "REJECT" => ("Từ chối phiếu", "audit-action-danger"),
            "CANCEL" => ("Hủy phiếu đã duyệt", "audit-action-danger"),
            "REOPEN" => ("Trả về nháp", "audit-action-warning"),
            "ADJUST" => ("Điều chỉnh tồn kho", "audit-action-success"),
            "" => ("Không xác định", "audit-action-neutral"),
            _ => (normalized, "audit-action-neutral")
        };
    }

    public static IReadOnlyList<AuditLogModuleOption> BuildModuleOptions(IEnumerable<string> rawModules)
    {
        var options = new List<AuditLogModuleOption>(DefaultModules);
        var seen = new HashSet<string>(options.Select(m => m.Key), StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawModules)
        {
            var canonical = NormalizeModuleKey(raw);
            if (string.IsNullOrEmpty(canonical) || !seen.Add(canonical))
                continue;
            var (_, label, _) = GetModuleDisplay(canonical);
            options.Add(new AuditLogModuleOption(canonical, label));
        }

        return options;
    }

    public static (AuditLogFilterRequest Filter, string? Error) NormalizeFilter(AuditLogFilterRequest? input)
    {
        var canonicalModule = NormalizeModuleKey(input?.Module);
        var keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim();
        var page = input?.Page is > 0 ? input.Page : 1;
        var pageSize = input is not null && AllowedPageSizes.Contains(input.PageSize) ? input.PageSize : 20;

        var normalized = new AuditLogFilterRequest
        {
            UserId = input?.UserId is > 0 ? input.UserId : null,
            FromDate = input?.FromDate,
            ToDate = input?.ToDate,
            Module = string.IsNullOrEmpty(canonicalModule) ? null : canonicalModule,
            Keyword = keyword,
            Page = page,
            PageSize = pageSize
        };

        var error = normalized.FromDate.HasValue && normalized.ToDate.HasValue && normalized.FromDate.Value > normalized.ToDate.Value
            ? InvalidDateRangeMessage
            : null;
        return (normalized, error);
    }

    public static (DateTime? FromInclusive, DateTime? ToExclusive) GetGmt7DateBounds(DateOnly? fromDate, DateOnly? toDate)
    {
        DateTime? fromInclusive = fromDate.HasValue
            ? fromDate.Value.ToDateTime(TimeOnly.MinValue)
            : null;
        DateTime? toExclusive = toDate.HasValue
            ? toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue)
            : null;
        return (fromInclusive, toExclusive);
    }

    public static IQueryable<AuditLog> ApplyFilter(IQueryable<AuditLog> query, AuditLogFilterRequest? input)
    {
        var (filter, _) = NormalizeFilter(input);

        if (filter.UserId.HasValue)
        {
            var userId = filter.UserId.Value;
            query = query.Where(log => log.UserId == userId);
        }

        if (!string.IsNullOrEmpty(filter.Module))
        {
            var rawModules = GetMatchingRawModules(filter.Module);
            query = query.Where(log => rawModules.Contains(log.Module));
        }

        var (fromInclusive, toExclusive) = GetGmt7DateBounds(filter.FromDate, filter.ToDate);
        if (fromInclusive.HasValue)
        {
            var start = fromInclusive.Value;
            query = query.Where(log => log.CreatedAt >= start);
        }

        if (toExclusive.HasValue)
        {
            var endExclusive = toExclusive.Value;
            query = query.Where(log => log.CreatedAt < endExclusive);
        }

        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var keyword = filter.Keyword.ToLower();
            var hasNumeric = long.TryParse(
                filter.Keyword.TrimStart('#'),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var numericId);

            if (hasNumeric)
            {
                query = query.Where(log =>
                    log.Id == numericId ||
                    log.ReferenceId == numericId ||
                    log.Action.ToLower().Contains(keyword) ||
                    log.Module.ToLower().Contains(keyword) ||
                    (log.Metadata != null && log.Metadata.ToLower().Contains(keyword)) ||
                    (log.User != null && (
                        log.User.FullName.ToLower().Contains(keyword) ||
                        log.User.Username.ToLower().Contains(keyword))));
            }
            else
            {
                query = query.Where(log =>
                    log.Action.ToLower().Contains(keyword) ||
                    log.Module.ToLower().Contains(keyword) ||
                    (log.Metadata != null && log.Metadata.ToLower().Contains(keyword)) ||
                    (log.User != null && (
                        log.User.FullName.ToLower().Contains(keyword) ||
                        log.User.Username.ToLower().Contains(keyword))));
            }
        }

        return query;
    }

    public static IReadOnlyList<AuditLogMetadataDetail> ParseMetadata(string? rawMetadata)
    {
        if (string.IsNullOrWhiteSpace(rawMetadata))
            return [];

        try
        {
            using var document = JsonDocument.Parse(rawMetadata);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return [new AuditLogMetadataDetail("Chi tiết", rawMetadata.Trim())];

            var details = new List<AuditLogMetadataDetail>();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var valueText = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => property.Value.GetRawText()
                };
                if (string.IsNullOrWhiteSpace(valueText))
                    continue;

                var (label, formattedValue) = FormatMetadataField(property.Name, valueText.Trim());
                details.Add(new AuditLogMetadataDetail(label, formattedValue));
            }

            return details;
        }
        catch (JsonException)
        {
            return [new AuditLogMetadataDetail("Chi tiết", rawMetadata.Trim())];
        }
    }

    private static (string Label, string Value) FormatMetadataField(string key, string value)
    {
        return key.Trim().ToLowerInvariant() switch
        {
            "reason" => ("Lý do", value),
            "type" => ("Loại xuất", value.ToUpperInvariant() switch
            {
                "DELIVERY" => "Xuất giao hàng",
                "DAMAGE" => "Xuất hư hỏng",
                "EXPIRED" => "Xuất hết hạn",
                _ => value
            }),
            "code" => ("Mã phiếu", value),
            "sourceid" or "source_id" => ("Sao chép từ phiếu", $"#{value}"),
            _ => (key, value)
        };
    }
}
