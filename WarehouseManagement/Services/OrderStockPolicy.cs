namespace WarehouseManagement.Services;

public static class OrderStockPolicy
{
    public static bool FitsAvailableStock(IEnumerable<(int ProductId, int Quantity)> lines, IReadOnlyDictionary<int, int> stock)
        => !GetProductsOverStock(lines, stock).Any();

    internal static IEnumerable<int> GetProductsOverStock(
        IEnumerable<(int ProductId, int Quantity)> lines, IReadOnlyDictionary<int, int> stock) =>
        lines.GroupBy(line => line.ProductId)
            .Where(group => group.Sum(line => (long)line.Quantity) > stock.GetValueOrDefault(group.Key))
            .Select(group => group.Key);
}
