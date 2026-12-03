using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class ProductPageViewModel
{
    public List<Product> Products { get; set; } = [];
    public List<Category> Categories { get; set; } = [];
    public List<Unit> Units { get; set; } = [];
    public CreateProductRequest Create { get; set; } = new() { HasExpiry = false };
    public UpdateProductRequest Edit { get; set; } = new() { HasExpiry = false };
    public int? EditingProductId { get; set; }
    public string? ActiveModal { get; set; }
}
