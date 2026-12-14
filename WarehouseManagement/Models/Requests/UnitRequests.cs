using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

// Only fields accepted from the client; navigation properties are excluded.
public class CreateUnitRequest
{
    private string _name = string.Empty;

    [Required(ErrorMessage = "Tên đơn vị tính không được để trống.")]
    [StringLength(50, ErrorMessage = "Tên đơn vị tính tối đa 50 ký tự.")]
    [RegularExpression(@".*\S.*", ErrorMessage = "Tên đơn vị tính không được để trống.")]
    public string Name
    {
        get => _name;
        set => _name = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Chọn trạng thái đơn vị tính.")]
    [RegularExpression("^(ACTIVE|INACTIVE)$", ErrorMessage = "Trạng thái không hợp lệ.")]
    public string Status { get; set; } = string.Empty;
}

public class UpdateUnitRequest : CreateUnitRequest;
