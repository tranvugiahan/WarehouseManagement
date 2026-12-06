using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class SupplierPageViewModel
{
    public List<Supplier> Suppliers { get; set; } = [];
    public CreateSupplierRequest Create { get; set; } = new() { Status = "ACTIVE" };
    public UpdateSupplierRequest Edit { get; set; } = new() { Status = "ACTIVE" };
    public int? EditingSupplierId { get; set; }
    public string? ActiveModal { get; set; }
}
