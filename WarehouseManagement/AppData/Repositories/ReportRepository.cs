using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class ReportRepository(WarehouseDbContext db) : IReportStore
{
    public async Task<List<VImportOrderTotal>> GetApprovedImportTotalsAsync(DateOnly? fromDate, DateOnly? toDate)
    {
        var query = db.VImportOrderTotals.AsNoTracking()
            .Where(row => row.Status == OrderStatus.Approved);

        if (fromDate.HasValue)
        {
            var from = fromDate.Value;
            query = query.Where(row => row.ImportDate >= from);
        }

        if (toDate.HasValue)
        {
            var to = toDate.Value;
            query = query.Where(row => row.ImportDate <= to);
        }

        return await query.ToListAsync();
    }

    public async Task<List<VExportOrderTotal>> GetApprovedExportTotalsAsync(DateOnly? fromDate, DateOnly? toDate)
    {
        var query = db.VExportOrderTotals.AsNoTracking()
            .Where(row => row.Status == OrderStatus.Approved);

        if (fromDate.HasValue)
        {
            var from = fromDate.Value;
            query = query.Where(row => row.ExportDate >= from);
        }

        if (toDate.HasValue)
        {
            var to = toDate.Value;
            query = query.Where(row => row.ExportDate <= to);
        }

        return await query.ToListAsync();
    }

    public async Task<List<VExportByDestination>> GetExportByDestinationAsync(DateOnly? fromDate, DateOnly? toDate)
    {
        var query = db.VExportByDestinations.AsNoTracking();

        if (fromDate.HasValue)
        {
            var from = fromDate.Value;
            query = query.Where(row => row.ExportDate >= from);
        }

        if (toDate.HasValue)
        {
            var to = toDate.Value;
            query = query.Where(row => row.ExportDate <= to);
        }

        return await query
            .OrderByDescending(row => row.ExportDate)
            .ThenBy(row => row.Destination)
            .ThenBy(row => row.ProductName)
            .ToListAsync();
    }

    public async Task<List<VDamageExpiredReport>> GetDamageExpiredReportsAsync(DateOnly? fromDate, DateOnly? toDate)
    {
        var query = db.VDamageExpiredReports.AsNoTracking();

        if (fromDate.HasValue)
        {
            var from = fromDate.Value;
            query = query.Where(row => row.ExportDate >= from);
        }

        if (toDate.HasValue)
        {
            var to = toDate.Value;
            query = query.Where(row => row.ExportDate <= to);
        }

        return await query
            .OrderByDescending(row => row.ExportDate)
            .ThenBy(row => row.ProductName)
            .ToListAsync();
    }
}
