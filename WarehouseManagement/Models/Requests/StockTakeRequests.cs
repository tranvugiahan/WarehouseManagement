namespace WarehouseManagement.Models.Requests;

public sealed class CreateStockTakeRequest
{
    public int? CategoryId { get; set; }
}

public sealed class UpdateStockTakeRequest
{
    public int StockTakeId { get; set; }

    public Dictionary<int, int?>? ActualQuantities { get; set; } = [];
}
