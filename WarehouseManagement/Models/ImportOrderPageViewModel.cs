namespace WarehouseManagement.Models;

public sealed class ImportOrderPageViewModel
{
    public List<VImportOrderTotal> Orders { get; set; } = [];
    public List<Supplier> ActiveSuppliers { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
}
