using System.Security.Cryptography;
using System.Text.Json;

namespace WarehouseManagement.Models;

internal static class OrderDraftVersion
{
    private sealed record ImportLine(int Id, int ProductId, int Quantity, decimal UnitPrice,
        DateOnly? ManufacturingDate, DateOnly? ExpiryDate);

    private sealed record ExportLine(int Id, int ProductId, int Quantity, decimal UnitPrice);

    public static string ForImport(ImportOrderDraftInfo draft) =>
        Import(draft.OrderId, draft.SupplierId, draft.ImportDate, draft.LastStatusHistoryId,
            draft.Details.Select(d => new ImportLine(d.Id, d.ProductId, d.Quantity, d.UnitPrice, d.ManufacturingDate, d.ExpiryDate)));

    public static string ForImport(ImportOrder order, IEnumerable<ImportOrderDetail> details, long lastStatusHistoryId) =>
        Import(order.Id, order.SupplierId, order.ImportDate, lastStatusHistoryId,
            details.Select(d => new ImportLine(d.Id, d.ProductId, d.Quantity, d.UnitPrice, d.ManufacturingDate, d.ExpiryDate)));

    public static string ForExport(ExportOrderDraftInfo draft) =>
        Export(draft.OrderId, draft.Type, draft.ExportDate, draft.Destination, draft.Reason, draft.LastStatusHistoryId,
            draft.Details.Select(d => new ExportLine(d.Id, d.ProductId, d.Quantity, d.UnitPrice)));

    public static string ForExport(ExportOrder order, IEnumerable<ExportOrderDetail> details, long lastStatusHistoryId) =>
        Export(order.Id, order.Type, order.ExportDate, order.Destination, order.Reason, lastStatusHistoryId,
            details.Select(d => new ExportLine(d.Id, d.ProductId, d.Quantity, d.UnitPrice)));

    private static string Import(int id, int supplierId, DateOnly date, long statusHistoryId, IEnumerable<ImportLine> lines) =>
        Hash(new { kind = "IMPORT", id, supplierId, date, statusHistoryId, lines = lines.OrderBy(d => d.Id) });

    private static string Export(int id, string type, DateOnly date, string? destination, string? reason,
        long statusHistoryId, IEnumerable<ExportLine> lines) =>
        Hash(new { kind = "EXPORT", id, type, date, destination, reason, statusHistoryId, lines = lines.OrderBy(d => d.Id) });

    private static string Hash<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
