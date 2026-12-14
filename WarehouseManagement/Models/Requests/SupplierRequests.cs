using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace WarehouseManagement.Models.Requests;

[AttributeUsage(AttributeTargets.Property)]
public sealed class SupplierPhoneAttribute : ValidationAttribute
{
    private static readonly Regex PhoneFormat = new(@"\A\+?(?:[0-9]|\([0-9]+\))(?:(?:[ ]+|[.-])?(?:[0-9]|\([0-9]+\)))*\z");

    public SupplierPhoneAttribute()
        : base("Số điện thoại không hợp lệ. Nhập ít nhất 6 chữ số và tối đa 20 ký tự kể cả dấu phân cách.") { }

    public override bool IsValid(object? value)
    {
        if (value is null)
            return true;
        if (value is not string text)
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return true;

        return trimmed.Length <= 20 &&
            trimmed.Count(char.IsAsciiDigit) >= 6 &&
            PhoneFormat.IsMatch(trimmed);
    }
}

// Only fields accepted from the client; navigation properties are excluded.
public class CreateSupplierRequest
{
    private string _name = string.Empty;
    private string? _phone;
    private string? _email;
    private string? _address;

    [Required, StringLength(150), RegularExpression(@".*\S.*", ErrorMessage = "Tên nhà cung cấp không được để trống.")]
    public string Name
    {
        get => _name;
        set => _name = value?.Trim() ?? string.Empty;
    }

    [SupplierPhone]
    public string? Phone
    {
        get => _phone;
        set => _phone = TrimOptional(value);
    }

    [StringLength(150), EmailAddress]
    public string? Email
    {
        get => _email;
        set => _email = TrimOptional(value);
    }

    [StringLength(255)]
    public string? Address
    {
        get => _address;
        set => _address = TrimOptional(value);
    }

    [Required, RegularExpression("^(ACTIVE|INACTIVE)$")]
    public string Status { get; set; } = string.Empty;

    private static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class UpdateSupplierRequest : CreateSupplierRequest;
