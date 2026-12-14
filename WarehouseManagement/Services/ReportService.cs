using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface IReportStore
{
    Task<List<VImportOrderTotal>> GetApprovedImportTotalsAsync(DateOnly? fromDate, DateOnly? toDate);
    Task<List<VExportOrderTotal>> GetApprovedExportTotalsAsync(DateOnly? fromDate, DateOnly? toDate);
    Task<List<VExportByDestination>> GetExportByDestinationAsync(DateOnly? fromDate, DateOnly? toDate);
    Task<List<VDamageExpiredReport>> GetDamageExpiredReportsAsync(DateOnly? fromDate, DateOnly? toDate);
}

public sealed class ReportService(IReportStore store)
{
    public const string InvalidFilterMessage =
        "Điều kiện lọc báo cáo không hợp lệ. Vui lòng kiểm tra lại loại báo cáo và khoảng thời gian.";

    public async Task<ReportViewModel> GetAsync(
        ReportKind kind,
        DateOnly? fromDate,
        DateOnly? toDate,
        bool hasInvalidFilterInput = false,
        DateTimeOffset? utcNow = null,
        int? page = null)
    {
        var effectiveKind = Enum.IsDefined(kind) ? kind : ReportKind.Movement;
        var todayGmt7 = DashboardPolicy.TodayGmt7(utcNow ?? DateTimeOffset.UtcNow);

        var model = new ReportViewModel
        {
            Kind = effectiveKind,
            FromDate = fromDate,
            ToDate = toDate,
            TodayGmt7 = todayGmt7
        };
        if (hasInvalidFilterInput || !Enum.IsDefined(kind))
        {
            model.Error = InvalidFilterMessage;
            return model;
        }

        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
        {
            model.Error = OrderFilterPolicy.InvalidDateRangeMessage;
            return model;
        }

        if (effectiveKind == ReportKind.Movement)
        {
            var imports = (await store.GetApprovedImportTotalsAsync(fromDate, toDate))
                .Where(row => string.Equals(row.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase)
                           && (!fromDate.HasValue || row.ImportDate >= fromDate.Value)
                           && (!toDate.HasValue || row.ImportDate <= toDate.Value))
                .ToList();

            var exports = (await store.GetApprovedExportTotalsAsync(fromDate, toDate))
                .Where(row => string.Equals(row.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase)
                           && (!fromDate.HasValue || row.ExportDate >= fromDate.Value)
                           && (!toDate.HasValue || row.ExportDate <= toDate.Value))
                .ToList();

            var importRows = imports.Select(row => new ReportMovementRow(
                row.ImportDate,
                "IN",
                "IMPORT",
                row.Code,
                row.SupplierName ?? string.Empty,
                row.TotalQuantity,
                row.TotalAmount));

            var exportRows = exports.Select(row => new ReportMovementRow(
                row.ExportDate,
                "OUT",
                row.Type,
                row.Code,
                row.Destination ?? string.Empty,
                row.TotalQuantity,
                row.TotalAmount));

            var allRows = importRows
                .Concat(exportRows)
                .OrderByDescending(row => row.Date)
                .ThenBy(row => row.Direction, StringComparer.Ordinal)
                .ThenBy(row => row.Reference, StringComparer.OrdinalIgnoreCase)
                .ToList();
            model.Movement = SelectPage(allRows, model, page);

            model.TotalImportQuantity = imports.Sum(row => (long)row.TotalQuantity);
            model.TotalImportAmount = imports.Sum(row => row.TotalAmount);
            model.TotalExportQuantity = exports.Sum(row => (long)row.TotalQuantity);
            model.TotalExportAmount = exports.Sum(row => row.TotalAmount);
            model.TotalDeliveryExportQuantity = exports.Where(row => row.Type == "DELIVERY").Sum(row => (long)row.TotalQuantity);
            model.TotalDeliveryExportAmount = exports.Where(row => row.Type == "DELIVERY").Sum(row => row.TotalAmount);
            model.TotalDamageExportQuantity = exports.Where(row => row.Type == "DAMAGE").Sum(row => (long)row.TotalQuantity);
            model.TotalDamageExportAmount = exports.Where(row => row.Type == "DAMAGE").Sum(row => row.TotalAmount);
            model.TotalExpiredExportQuantity = exports.Where(row => row.Type == "EXPIRED").Sum(row => (long)row.TotalQuantity);
            model.TotalExpiredExportAmount = exports.Where(row => row.Type == "EXPIRED").Sum(row => row.TotalAmount);
        }
        else if (effectiveKind == ReportKind.Delivery)
        {
            var deliveries = (await store.GetExportByDestinationAsync(fromDate, toDate))
                .Where(row => (!fromDate.HasValue || row.ExportDate >= fromDate.Value)
                           && (!toDate.HasValue || row.ExportDate <= toDate.Value))
                .OrderByDescending(row => row.ExportDate)
                .ThenBy(row => row.Destination, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.ProductName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Destination, StringComparer.Ordinal)
                .ThenBy(row => row.ProductId)
                .ToList();

            model.Deliveries = SelectPage(deliveries, model, page);
            model.TotalDeliveryQuantity = deliveries.Sum(row => (long)(row.TotalQuantity ?? 0));
            model.TotalDeliveryAmount = deliveries.Sum(row => row.TotalAmount ?? 0m);
        }
        else
        {
            var damaged = (await store.GetDamageExpiredReportsAsync(fromDate, toDate))
                .Where(row => (!fromDate.HasValue || row.ExportDate >= fromDate.Value)
                           && (!toDate.HasValue || row.ExportDate <= toDate.Value))
                .OrderByDescending(row => row.ExportDate)
                .ThenBy(row => row.ProductName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.ExportOrderId)
                .ThenBy(row => row.ProductId)
                .ThenBy(row => row.Quantity)
                .ThenBy(row => row.Amount)
                .ToList();

            model.DamageExpired = SelectPage(damaged, model, page);
            model.TotalDamageExpiredQuantity = damaged.Sum(row => (long)row.Quantity);
            model.TotalDamageExpiredAmount = damaged.Sum(row => row.Amount ?? 0m);
        }

        return model;
    }

    private static List<T> SelectPage<T>(List<T> rows, ReportViewModel model, int? requestedPage)
    {
        model.TotalCount = rows.Count;
        if (!requestedPage.HasValue)
            return rows;

        model.Page = Math.Clamp(requestedPage.Value, 1, model.TotalPages);
        return rows.Skip((model.Page - 1) * model.PageSize).Take(model.PageSize).ToList();
    }
}
