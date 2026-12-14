namespace WarehouseManagement.Models.Requests;

public sealed class InventoryFilterRequest
{
    public int? ProductId { get; set; }
    public int? CategoryId { get; set; }
    public string? Keyword { get; set; }
    public int Page { get; set; } = 1;

    public bool HasActiveFilters =>
        (ProductId.HasValue && ProductId.Value > 0) ||
        (CategoryId.HasValue && CategoryId.Value > 0) ||
        !string.IsNullOrEmpty(Keyword);
}
