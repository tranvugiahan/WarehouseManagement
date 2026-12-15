using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN")]
public class UserController(UserAccountService accounts) : Controller
{
    public async Task<IActionResult> Index() => await ShowIndexAsync(new UserPageViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateUserRequest request)
    {
        if (!TryGetAdminId(out var adminId)) return Unauthorized();
        if (ModelState.IsValid)
        {
            if (await accounts.CreateAsync(request, adminId) is not null)
            {
                TempData["SuccessMessage"] = "Tạo tài khoản thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, "Tên đăng nhập hoặc email đã tồn tại.");
        }
        return await ShowIndexAsync(new UserPageViewModel { Create = request, ActiveModal = "createUserModal" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateUserRequest request, string? confirmPassword)
    {
        if (!TryGetAdminId(out var adminId)) return Unauthorized();
        if ((!string.IsNullOrEmpty(request.NewPassword) || !string.IsNullOrEmpty(confirmPassword))
            && request.NewPassword != confirmPassword)
            ModelState.AddModelError("Edit.NewPassword", "Mật khẩu xác nhận không khớp.");
        if (ModelState.IsValid)
        {
            var result = await accounts.UpdateAsync(id, request, adminId);
            if (result == UpdateUserResult.Updated)
            {
                TempData["SuccessMessage"] = "Cập nhật tài khoản thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, UpdateError(result));
        }
        return await ShowIndexAsync(new UserPageViewModel
        {
            Edit = request, EditingUserId = id, ActiveModal = "editUserModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignRole(int id, [Bind(Prefix = "AssignRole")] AssignUserRoleRequest request)
    {
        if (!TryGetAdminId(out var adminId)) return Unauthorized();
        if (ModelState.IsValid)
        {
            var result = await accounts.AssignRoleAsync(id, request.Role, adminId);
            TempData[result == UpdateUserResult.Updated ? "SuccessMessage" : "ErrorMessage"] =
                result == UpdateUserResult.Updated ? "Gán vai trò thành công." : UpdateError(result);
        }
        else TempData["ErrorMessage"] = "Vui lòng chọn vai trò hợp lệ.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        if (!TryGetAdminId(out var adminId)) return Unauthorized();
        var result = await accounts.ActivateAsync(id, adminId);
        TempData[result == ActivateUserResult.NotFound ? "ErrorMessage" : "SuccessMessage"] =
            result == ActivateUserResult.NotFound ? "Không tìm thấy tài khoản." : "Đã kích hoạt lại tài khoản.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!TryGetAdminId(out var adminId)) return Unauthorized();
        var result = await accounts.DeactivateAsync(id, adminId);
        var error = result switch
        {
            DeactivateUserResult.NotFound => "Không tìm thấy tài khoản.",
            DeactivateUserResult.SelfDenied => "Bạn không thể vô hiệu hóa tài khoản đang đăng nhập. Vui lòng chọn tài khoản khác.",
            _ => null
        };
        TempData[error is null ? "SuccessMessage" : "ErrorMessage"] = error ?? "Đã vô hiệu hóa tài khoản.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowIndexAsync(UserPageViewModel model)
    {
        Response.Headers.CacheControl = "no-store";
        model.Users = await accounts.ListAsync();
        return View("Index", model);
    }

    private static string UpdateError(UpdateUserResult result) => result switch
    {
        UpdateUserResult.NotFound => "Không tìm thấy tài khoản.",
        UpdateUserResult.SelfPasswordDenied => "Hãy đổi mật khẩu của bạn ở trang cá nhân.",
        UpdateUserResult.SelfRoleDenied => "Không thể thay đổi vai trò của tài khoản đang sử dụng.",
        _ => "Tên đăng nhập hoặc email đã tồn tại."
    };

    private bool TryGetAdminId(out int adminId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out adminId);
}
