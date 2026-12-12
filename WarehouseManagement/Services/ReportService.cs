using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public sealed class ReportService(WarehouseDbContext db)
{
    public async Task<ReportViewModel> GetAsync(ReportKind kind, DateOnly? fromDate, DateOnly? toDate)
    {
        var model = new ReportViewModel { Kind = kind, FromDate = fromDate, ToDate = toDate };
        if (fromDate.HasValue && toDate.HasValue && fromDate > toDate)
        {
            model.Error = OrderFilterPolicy.InvalidDateRangeMessage;
            return model;
        }
        if (kind == ReportKind.Movement)
        {
            var imports = db.VImportOrderTotals.AsNoTracking().Where(row => row.Status == "APPROVED");
            var exports = db.VExportOrderTotals.AsNoTracking().Where(row => row.Status == "APPROVED");
            if (fromDate.HasValue) { var from = fromDate.Value; imports = imports.Where(row => row.ImportDate >= from); exports = exports.Where(row => row.ExportDate >= from); }
            if (toDate.HasValue) { var to = toDate.Value; imports = imports.Where(row => row.ImportDate <= to); exports = exports.Where(row => row.ExportDate <= to); }
            var importRows = await imports.Select(row => new ReportMovementRow(row.ImportDate, "IN", row.Code, row.SupplierName, row.TotalQuantity, row.TotalAmount)).ToListAsync();
            var exportRows = await exports.Select(row => new ReportMovementRow(row.ExportDate, "OUT", row.Code, row.Destination ?? string.Empty, row.TotalQuantity, row.TotalAmount)).ToListAsync();
            model.Movement = importRows.Concat(exportRows).OrderByDescending(row => row.Date).ThenBy(row => row.Direction).ToList();
        }
        else if (kind == ReportKind.Delivery)
        {
            var query = db.VExportByDestinations.AsNoTracking();
            if (fromDate.HasValue) { var from = fromDate.Value; query = query.Where(row => row.ExportDate >= from); }
            if (toDate.HasValue) { var to = toDate.Value; query = query.Where(row => row.ExportDate <= to); }
            model.Deliveries = await query.OrderByDescending(row => row.ExportDate).ThenBy(row => row.Destination).ThenBy(row => row.ProductName).ToListAsync();
        }
        else
        {
            var query = db.VDamageExpiredReports.AsNoTracking();
            if (fromDate.HasValue) { var from = fromDate.Value; query = query.Where(row => row.ExportDate >= from); }
            if (toDate.HasValue) { var to = toDate.Value; query = query.Where(row => row.ExportDate <= to); }
            model.DamageExpired = await query.OrderByDescending(row => row.ExportDate).ThenBy(row => row.ProductName).ToListAsync();
        }
        return model;
    }
}
