namespace WarehouseManagement.Models.Requests;

public sealed class CreateStockTakeRequest
{
    public int? CategoryId { get; set; }

    public Dictionary<int, int?>? ActualQuantities { get; set; }
}

public sealed class UpdateStockTakeRequest
{
    public int StockTakeId { get; set; }

    public Dictionary<int, int?>? ActualQuantities { get; set; } = [];
}

public sealed class StockTakeFilterRequest
{
    public int Page { get; set; } = 1;
    public string? Status { get; set; }

    public DateOnly? FromDate { get; set; }

    public DateOnly? ToDate { get; set; }

    public string? Keyword { get; set; }
}
