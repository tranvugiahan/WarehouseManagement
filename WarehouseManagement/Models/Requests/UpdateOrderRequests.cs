using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

public sealed class UpdateImportOrderRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn nhà cung cấp hợp lệ.")]
    public int SupplierId { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày nhập kho.")]
    public DateOnly? ImportDate { get; set; }

    public bool SubmitAfterSave { get; set; }

    [StringLength(64)]
    public string? Version { get; set; }

    public List<UpdateImportOrderDetailRequest> Details { get; set; } = [];
}

public sealed class UpdateImportOrderDetailRequest
{
    [Range(0, int.MaxValue, ErrorMessage = "Mã dòng chi tiết không hợp lệ.")]
    public int Id { get; set; }

    public int? ProductId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Số lượng nhập phải lớn hơn 0.")]
    public int Quantity { get; set; }

    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true, ErrorMessage = "Đơn giá nhập không được âm.")]
    public decimal UnitPrice { get; set; }

    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
}

public sealed class UpdateExportOrderRequest
{
    [Required(ErrorMessage = "Vui lòng chọn ngày xuất kho.")]
    public DateOnly? ExportDate { get; set; }

    [StringLength(255, ErrorMessage = "Nơi nhận không được vượt quá 255 ký tự.")]
    public string? Destination { get; set; }

    [StringLength(500, ErrorMessage = "Lý do không được vượt quá 500 ký tự.")]
    public string? Reason { get; set; }

    public string? Type { get; set; }
    public bool SubmitAfterSave { get; set; }

    [StringLength(64)]
    public string? Version { get; set; }

    public List<UpdateExportOrderDetailRequest> Details { get; set; } = [];
}

public sealed class UpdateExportOrderDetailRequest
{
    [Range(0, int.MaxValue, ErrorMessage = "Mã dòng chi tiết không hợp lệ.")]
    public int Id { get; set; }

    public int? ProductId { get; set; }
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Số lượng xuất phải lớn hơn 0.")]
    public int Quantity { get; set; }

    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true, ErrorMessage = "Đơn giá xuất không được âm.")]
    public decimal UnitPrice { get; set; }
}
