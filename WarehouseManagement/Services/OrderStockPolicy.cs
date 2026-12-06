namespace WarehouseManagement.Services;

public static class OrderStockPolicy
{
    public static bool FitsAvailableStock(IEnumerable<(int ProductId, int Quantity)> lines, IReadOnlyDictionary<int, int> stock)
    {
        return lines.GroupBy(line => line.ProductId).All(group =>
            group.Sum(line => (long)line.Quantity) <= stock.GetValueOrDefault(group.Key));
    }
}
