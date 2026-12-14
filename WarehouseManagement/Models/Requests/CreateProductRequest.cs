using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Models.Requests;

public class CreateProductRequest : IValidatableObject
{
    private string _sku = string.Empty;
    private string? _barcode;
    private string _name = string.Empty;

    [Required, StringLength(50, ErrorMessage = "SKU tối đa {1} ký tự."), RegularExpression(@".*\S.*", ErrorMessage = "SKU không được để trống.")]
    public string Sku
    {
        get => _sku;
        set => _sku = value?.Trim() ?? string.Empty;
    }

    [StringLength(50, ErrorMessage = "Barcode tối đa {1} ký tự.")]
    public string? Barcode
    {
        get => _barcode;
        set => _barcode = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    [Required, StringLength(200, ErrorMessage = "Tên sản phẩm tối đa {1} ký tự."), RegularExpression(@".*\S.*", ErrorMessage = "Tên sản phẩm không được để trống.")]
    public string Name
    {
        get => _name;
        set => _name = value?.Trim() ?? string.Empty;
    }

    [Required, Range(1, int.MaxValue)]
    public int? CategoryId { get; set; }

    [Required, Range(1, int.MaxValue)]
    public int? UnitId { get; set; }

    [Required, Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? CostPrice { get; set; }

    [Required, Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? ExportPrice { get; set; }

    [Required, Range(0, int.MaxValue)]
    public int? MinimumStock { get; set; }

    [Required]
    public bool? HasExpiry { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CostPrice is { } costPrice && decimal.Round(costPrice, 2) != costPrice)
            yield return new ValidationResult("Giá nhập chỉ được có tối đa 2 chữ số thập phân.", [nameof(CostPrice)]);

        if (ExportPrice is { } exportPrice && decimal.Round(exportPrice, 2) != exportPrice)
            yield return new ValidationResult("Giá xuất chỉ được có tối đa 2 chữ số thập phân.", [nameof(ExportPrice)]);
    }
}

public sealed class UpdateProductRequest : CreateProductRequest;
