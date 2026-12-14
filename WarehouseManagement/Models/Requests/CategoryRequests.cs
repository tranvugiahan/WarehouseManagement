using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

// Only fields accepted from the client; navigation properties are excluded.
public class CreateCategoryRequest
{
    private string _name = string.Empty;

    [Required(ErrorMessage = "Tên nhóm hàng không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên nhóm hàng tối đa 100 ký tự.")]
    [RegularExpression(@".*\S.*", ErrorMessage = "Tên nhóm hàng không được để trống.")]
    public string Name
    {
        get => _name;
        set => _name = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Chọn trạng thái nhóm hàng.")]
    [RegularExpression("^(ACTIVE|INACTIVE)$", ErrorMessage = "Trạng thái không hợp lệ.")]
    public string Status { get; set; } = string.Empty;
}

public class UpdateCategoryRequest : CreateCategoryRequest;
