namespace WarehouseManagement.Models;

public sealed class ExportOrderPageViewModel
{
    public List<VExportOrderTotal> Orders { get; set; } = [];
    public List<Product> ActiveProducts { get; set; } = [];
    public bool IsDamaged { get; set; }
}
