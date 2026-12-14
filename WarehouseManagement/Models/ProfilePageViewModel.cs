using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

public sealed class ProfilePageViewModel : ChangePasswordRequest
{
    public UserSummary Profile { get; set; } = null!;
    public UpdateProfileRequest Edit { get; set; } = new();
}
