using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface INotificationStore
{
    Task<List<VLowStockAlert>> GetLowStockAlertsAsync(CancellationToken cancellationToken = default);
    Task<NotificationDocumentCounts> GetPendingApprovalCountsAsync(CancellationToken cancellationToken = default);
    Task<NotificationDocumentCounts> GetRejectedOrderCountsAsync(
        int userId,
        bool includeDamagedExports,
        CancellationToken cancellationToken = default);
}

public sealed class NotificationService(
    INotificationStore store,
    ExpiryAlertService expiryAlerts)
{
    public const string LowStockAlertsUrl = "/Inventory/Index#low-stock-alerts";
    public const string ExpiredAlertsUrl = "/Inventory/Index?filter=expired#expiry-alerts";
    public const string ExpiringAlertsUrl = "/Inventory/Index?filter=expiring#expiry-alerts";
    public const string PendingImportUrl = "/ImportOrder/Index?Status=PENDING";
    public const string PendingDeliveryExportUrl = "/ExportOrder/Index?Status=PENDING";
    public const string PendingDamagedExportUrl = "/ExportOrder/Damaged?Status=PENDING";
    public const string PendingStockTakeUrl = "/StockTake/Index?Status=PENDING";
    public const string RejectedImportUrl = "/ImportOrder/Index?Status=REJECTED";
    public const string RejectedDeliveryExportUrl = "/ExportOrder/Index?Status=REJECTED";
    public const string RejectedDamagedExportUrl = "/ExportOrder/Damaged?Status=REJECTED";
    public const string RejectedStockTakeUrl = "/StockTake/Index?Status=REJECTED";

    public static string? ClassifyLowStockSeverity(int quantity, int minimumStock, string? productStatus = "ACTIVE")
    {
        if (!InventoryService.IsLowStockAlert(quantity, minimumStock, productStatus))
            return null;

        if (quantity <= 0)
            return NotificationSeverity.Critical;

        if (minimumStock > 0 && quantity <= minimumStock / 2m)
            return NotificationSeverity.Critical;

        return NotificationSeverity.Warning;
    }

    public async Task<NotificationSummaryResponse?> GetSummaryAsync(
        ClaimsPrincipal? user,
        DateTimeOffset? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        if (!DashboardPolicy.TryResolveActor(user, out var userId, out var role))
            return null;

        var canApprove = DashboardPolicy.CanApproveOrders(role);
        var generatedAtGmt7 = DashboardPolicy.ToGmt7(utcNow ?? DateTimeOffset.UtcNow);

        var items = new List<NotificationItemDto>();
        var signatureTokens = new List<string>
        {
            $"actor:{DashboardPolicy.GetRoleCode(role)}:{userId}"
        };

        // 1. Hết hàng & Tồn kho mức nguy cấp / tồn kho thấp (mọi vai trò đăng nhập)
        var lowStockRows = await store.GetLowStockAlertsAsync(cancellationToken);
        var outOfStockCount = 0;
        var severelyLowCount = 0;
        var warningStockCount = 0;

        foreach (var row in lowStockRows)
        {
            var severity = ClassifyLowStockSeverity(row.Quantity, row.MinimumStock, row.ProductStatus);
            if (severity is null)
                continue;

            if (severity == NotificationSeverity.Critical)
            {
                if (row.Quantity <= 0)
                    outOfStockCount++;
                else
                    severelyLowCount++;
            }
            else
            {
                warningStockCount++;
            }
        }

        var criticalStockCount = outOfStockCount + severelyLowCount;
        if (criticalStockCount > 0)
        {
            var (title, description) = (outOfStockCount > 0, severelyLowCount > 0) switch
            {
                (true, true) => (
                    "Hết hàng & tồn kho nguy cấp",
                    $"{outOfStockCount} sản phẩm hết hàng, {severelyLowCount} sản phẩm còn ≤ 50% định mức tối thiểu."),
                (true, false) => (
                    "Sản phẩm đã hết hàng",
                    $"{outOfStockCount} sản phẩm đang kinh doanh đã hết hàng (tồn = 0)."),
                _ => (
                    "Tồn kho mức nguy cấp",
                    $"{severelyLowCount} sản phẩm có tồn kho ≤ 50% định mức tối thiểu.")
            };

            items.Add(new NotificationItemDto(
                "low-stock-critical",
                NotificationSeverity.Critical,
                title,
                description,
                criticalStockCount,
                LowStockAlertsUrl,
                "fa-triangle-exclamation"));
            signatureTokens.Add($"low-stock-critical:{outOfStockCount}:{severelyLowCount}");
        }

        if (warningStockCount > 0)
        {
            items.Add(new NotificationItemDto(
                "low-stock-warning",
                NotificationSeverity.Warning,
                "Cảnh báo tồn kho thấp",
                $"{warningStockCount} sản phẩm có tồn kho ở mức thấp (≤ định mức tối thiểu).",
                warningStockCount,
                LowStockAlertsUrl,
                "fa-boxes-stacked"));
            signatureTokens.Add($"low-stock-warning:{warningStockCount}");
        }

        // 2. Đã quá HSD & Sắp hết hạn (mọi vai trò đăng nhập, ngưỡng cấu hình BL37)
        var expirySummary = await expiryAlerts.GetSummaryAsync();
        if (expirySummary.ExpiredProductCount > 0)
        {
            items.Add(new NotificationItemDto(
                "expiry-expired",
                NotificationSeverity.Critical,
                "Sản phẩm đã quá hạn sử dụng",
                $"{expirySummary.ExpiredProductCount} sản phẩm ({expirySummary.ExpiredAlertCount} dòng nhập) đã quá HSD và vẫn còn tồn.",
                expirySummary.ExpiredProductCount,
                ExpiredAlertsUrl,
                "fa-calendar-xmark"));
            signatureTokens.Add($"expiry-expired:{expirySummary.ExpiredProductCount}:{expirySummary.ExpiredAlertCount}");
        }

        if (expirySummary.ExpiringProductCount > 0)
        {
            var expiringDescription = expirySummary.WarningThresholdDays == 0
                ? $"{expirySummary.ExpiringProductCount} sản phẩm ({expirySummary.ExpiringAlertCount} dòng nhập) hết hạn trong hôm nay."
                : $"{expirySummary.ExpiringProductCount} sản phẩm ({expirySummary.ExpiringAlertCount} dòng nhập) sắp hết hạn trong {expirySummary.WarningThresholdDays} ngày.";

            items.Add(new NotificationItemDto(
                "expiry-expiring",
                NotificationSeverity.Warning,
                "Sản phẩm sắp hết hạn sử dụng",
                expiringDescription,
                expirySummary.ExpiringProductCount,
                ExpiringAlertsUrl,
                "fa-hourglass-half"));
            signatureTokens.Add($"expiry-expiring:{expirySummary.ExpiringProductCount}:{expirySummary.ExpiringAlertCount}:{expirySummary.WarningThresholdDays}");
        }

        // 3. Phiếu bị từ chối (REJECTED) của chính người dùng (Employee chỉ gồm phiếu được phép xem)
        var rejected = await store.GetRejectedOrderCountsAsync(userId, includeDamagedExports: canApprove, cancellationToken);
        if (rejected.ImportCount > 0)
        {
            items.Add(new NotificationItemDto(
                "rejected-import",
                NotificationSeverity.Warning,
                "Phiếu nhập bị từ chối",
                $"{rejected.ImportCount} phiếu nhập của bạn bị từ chối, cần kiểm tra và xử lý lại.",
                rejected.ImportCount,
                RejectedImportUrl,
                "fa-rotate-left"));
            signatureTokens.Add($"rejected-import:{rejected.ImportCount}");
        }

        if (rejected.DeliveryExportCount > 0)
        {
            items.Add(new NotificationItemDto(
                "rejected-export-delivery",
                NotificationSeverity.Warning,
                "Phiếu xuất giao hàng bị từ chối",
                $"{rejected.DeliveryExportCount} phiếu xuất giao hàng của bạn bị từ chối, cần xử lý lại.",
                rejected.DeliveryExportCount,
                RejectedDeliveryExportUrl,
                "fa-rotate-left"));
            signatureTokens.Add($"rejected-export-delivery:{rejected.DeliveryExportCount}");
        }

        if (canApprove && rejected.DamagedExportCount > 0)
        {
            items.Add(new NotificationItemDto(
                "rejected-export-damaged",
                NotificationSeverity.Warning,
                "Phiếu xuất hư hỏng / hết hạn bị từ chối",
                $"{rejected.DamagedExportCount} phiếu xuất hủy / hết hạn của bạn bị từ chối, cần xử lý lại.",
                rejected.DamagedExportCount,
                RejectedDamagedExportUrl,
                "fa-rotate-left"));
            signatureTokens.Add($"rejected-export-damaged:{rejected.DamagedExportCount}");
        }

        if (rejected.StockTakeCount > 0)
        {
            items.Add(new NotificationItemDto(
                "rejected-stocktake",
                NotificationSeverity.Warning,
                "Phiếu kiểm kê bị từ chối",
                $"{rejected.StockTakeCount} phiếu kiểm kê của bạn bị từ chối, cần mở lại và cập nhật.",
                rejected.StockTakeCount,
                RejectedStockTakeUrl,
                "fa-clipboard-list"));
            signatureTokens.Add($"rejected-stocktake:{rejected.StockTakeCount}");
        }

        // 4. Phiếu chờ duyệt (PENDING) — CHỈ dành cho ADMIN và MANAGER
        if (canApprove)
        {
            var pending = await store.GetPendingApprovalCountsAsync(cancellationToken);
            if (pending.ImportCount > 0)
            {
                items.Add(new NotificationItemDto(
                    "pending-import",
                    NotificationSeverity.Info,
                    "Phiếu nhập chờ duyệt",
                    $"{pending.ImportCount} phiếu nhập đang chờ phê duyệt.",
                    pending.ImportCount,
                    PendingImportUrl,
                    "fa-file-import"));
                signatureTokens.Add($"pending-import:{pending.ImportCount}");
            }

            if (pending.DeliveryExportCount > 0)
            {
                items.Add(new NotificationItemDto(
                    "pending-export-delivery",
                    NotificationSeverity.Info,
                    "Phiếu xuất giao hàng chờ duyệt",
                    $"{pending.DeliveryExportCount} phiếu xuất giao hàng đang chờ phê duyệt.",
                    pending.DeliveryExportCount,
                    PendingDeliveryExportUrl,
                    "fa-truck-fast"));
                signatureTokens.Add($"pending-export-delivery:{pending.DeliveryExportCount}");
            }

            if (pending.DamagedExportCount > 0)
            {
                items.Add(new NotificationItemDto(
                    "pending-export-damaged",
                    NotificationSeverity.Info,
                    "Phiếu xuất hư hỏng / hết hạn chờ duyệt",
                    $"{pending.DamagedExportCount} phiếu xuất hủy / hết hạn đang chờ phê duyệt.",
                    pending.DamagedExportCount,
                    PendingDamagedExportUrl,
                    "fa-box-open"));
                signatureTokens.Add($"pending-export-damaged:{pending.DamagedExportCount}");
            }

            if (pending.StockTakeCount > 0)
            {
                items.Add(new NotificationItemDto(
                    "pending-stocktake",
                    NotificationSeverity.Info,
                    "Phiếu kiểm kê chờ duyệt",
                    $"{pending.StockTakeCount} phiếu kiểm kê đang chờ phê duyệt điều chỉnh tồn.",
                    pending.StockTakeCount,
                    PendingStockTakeUrl,
                    "fa-clipboard-check"));
                signatureTokens.Add($"pending-stocktake:{pending.StockTakeCount}");
            }
        }

        var orderedItems = items
            .OrderBy(item => NotificationSeverity.Priority(item.Severity))
            .ToList();

        var criticalCount = orderedItems.Count(item => item.Severity == NotificationSeverity.Critical);
        var signature = orderedItems.Count == 0
            ? string.Empty
            : ComputeSignature(signatureTokens);

        return new NotificationSummaryResponse(
            orderedItems.Count,
            criticalCount,
            signature,
            generatedAtGmt7,
            orderedItems);
    }

    private static string ComputeSignature(IReadOnlyList<string> tokens)
    {
        var payload = string.Join('|', tokens);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash[..12]).ToLowerInvariant();
    }
}
