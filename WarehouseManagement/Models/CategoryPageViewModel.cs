using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class CategoryPageViewModel
{
    public List<Category> Categories { get; set; } = [];
    public List<Unit> Units { get; set; } = [];
    public CreateCategoryRequest Create { get; set; } = new() { Status = "ACTIVE" };
    public UpdateCategoryRequest Edit { get; set; } = new() { Status = "ACTIVE" };
    public int? EditingCategoryId { get; set; }
    public string? ActiveModal { get; set; }
}
