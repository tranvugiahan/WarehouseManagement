using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum ExportOrderFilterScope
{
    DeliveryOnly,
    DamagedOnly,
    AllExports
}

public static class OrderFilterPolicy
{
    public const string InvalidDateRangeMessage = "Từ ngày không được lớn hơn đến ngày.";

    public static string NormalizeExportTypeFilter(string? type, ExportOrderFilterScope scope)
    {
        var normalized = type?.Trim().ToUpperInvariant() ?? string.Empty;
        return scope switch
        {
            ExportOrderFilterScope.DeliveryOnly => normalized == "DELIVERY" ? "DELIVERY" : string.Empty,
            ExportOrderFilterScope.DamagedOnly => normalized is "DAMAGE" or "EXPIRED" ? normalized : string.Empty,
            ExportOrderFilterScope.AllExports => normalized is "DELIVERY" or "DAMAGE" or "EXPIRED" ? normalized : string.Empty,
            _ => string.Empty
        };
    }

    public static (ImportOrderFilterRequest Filter, string? Error) NormalizeImportFilter(ImportOrderFilterRequest? input)
    {
        var keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim();
        var normalized = new ImportOrderFilterRequest
        {
            Status = OrderService.NormalizeStatusFilter(input?.Status),
            FromDate = input?.FromDate,
            ToDate = input?.ToDate,
            SupplierId = input?.SupplierId is > 0 ? input.SupplierId : null,
            Keyword = keyword,
            Type = null,
            Destination = null
        };

        var error = normalized.FromDate.HasValue && normalized.ToDate.HasValue && normalized.FromDate.Value > normalized.ToDate.Value
            ? InvalidDateRangeMessage
            : null;
        return (normalized, error);
    }

    public static (ExportOrderFilterRequest Filter, string? Error) NormalizeExportFilter(
        ExportOrderFilterRequest? input, ExportOrderFilterScope scope)
    {
        var normalizedType = NormalizeExportTypeFilter(input?.Type, scope);
        var destinationApplies = scope == ExportOrderFilterScope.DeliveryOnly ||
            (scope == ExportOrderFilterScope.AllExports && normalizedType is "" or "DELIVERY");
        var destination = destinationApplies && !string.IsNullOrWhiteSpace(input?.Destination)
            ? input.Destination.Trim()
            : null;
        var keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim();

        var normalized = new ExportOrderFilterRequest
        {
            Type = normalizedType,
            Status = OrderService.NormalizeStatusFilter(input?.Status),
            FromDate = input?.FromDate,
            ToDate = input?.ToDate,
            Destination = destination,
            Keyword = keyword,
            SupplierId = null
        };

        var error = normalized.FromDate.HasValue && normalized.ToDate.HasValue && normalized.FromDate.Value > normalized.ToDate.Value
            ? InvalidDateRangeMessage
            : null;
        return (normalized, error);
    }

    public static IQueryable<VImportOrderTotal> ApplyImportFilter(
        IQueryable<VImportOrderTotal> query, ImportOrderFilterRequest? input)
    {
        var (filter, _) = NormalizeImportFilter(input);

        if (!string.IsNullOrEmpty(filter.Status))
            query = query.Where(o => o.Status == filter.Status);

        if (filter.FromDate.HasValue)
        {
            var fromDate = filter.FromDate.Value;
            query = query.Where(o => o.ImportDate >= fromDate);
        }

        if (filter.ToDate.HasValue)
        {
            var toDate = filter.ToDate.Value;
            query = query.Where(o => o.ImportDate <= toDate);
        }

        if (filter.SupplierId.HasValue)
        {
            var supplierId = filter.SupplierId.Value;
            query = query.Where(o => o.SupplierId == supplierId);
        }

        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var keyword = filter.Keyword.ToLower();
            query = query.Where(o =>
                o.Code.ToLower().Contains(keyword) ||
                o.SupplierName.ToLower().Contains(keyword));
        }

        return query;
    }

    public static IQueryable<VExportOrderTotal> ApplyExportFilter(
        IQueryable<VExportOrderTotal> query, ExportOrderFilterRequest? input, ExportOrderFilterScope scope)
    {
        var (filter, _) = NormalizeExportFilter(input, scope);

        query = scope switch
        {
            ExportOrderFilterScope.DeliveryOnly => query.Where(o => o.Type == "DELIVERY"),
            ExportOrderFilterScope.DamagedOnly => query.Where(o => o.Type == "DAMAGE" || o.Type == "EXPIRED"),
            ExportOrderFilterScope.AllExports => query.Where(o => o.Type == "DELIVERY" || o.Type == "DAMAGE" || o.Type == "EXPIRED"),
            _ => query.Where(o => false)
        };

        if (!string.IsNullOrEmpty(filter.Type))
        {
            var type = filter.Type;
            query = query.Where(o => o.Type == type);
        }

        if (!string.IsNullOrEmpty(filter.Status))
        {
            var status = filter.Status;
            query = query.Where(o => o.Status == status);
        }

        if (filter.FromDate.HasValue)
        {
            var fromDate = filter.FromDate.Value;
            query = query.Where(o => o.ExportDate >= fromDate);
        }

        if (filter.ToDate.HasValue)
        {
            var toDate = filter.ToDate.Value;
            query = query.Where(o => o.ExportDate <= toDate);
        }

        if (!string.IsNullOrEmpty(filter.Destination))
        {
            var destination = filter.Destination.ToLower();
            query = query.Where(o =>
                o.Type == "DELIVERY" &&
                o.Destination != null &&
                o.Destination.ToLower().Contains(destination));
        }

        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var keyword = filter.Keyword.ToLower();
            query = query.Where(o =>
                o.Code.ToLower().Contains(keyword) ||
                (o.Destination != null && o.Destination.ToLower().Contains(keyword)) ||
                o.Type.ToLower().Contains(keyword));
        }

        return query;
    }
}
