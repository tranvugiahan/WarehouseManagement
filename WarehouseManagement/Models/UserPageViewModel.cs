using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public sealed class UserPageViewModel
{
    public IReadOnlyList<UserSummary> Users { get; set; } = [];
    public CreateUserRequest Create { get; set; } = new();
    public UpdateUserRequest Edit { get; set; } = new();
    public AssignUserRoleRequest AssignRole { get; set; } = new();
    public int? EditingUserId { get; set; }
    public string? ActiveModal { get; set; }
}
