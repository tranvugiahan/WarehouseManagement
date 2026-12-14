using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class AccountController : Controller
{
    private readonly AuthService auth;
    private readonly UserAccountService accounts;

    public AccountController(AuthService auth, UserAccountService accounts)
    {
        this.auth = auth;
        this.accounts = accounts;
    }

    public async Task<IActionResult> Profile()
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var profile = await accounts.GetProfileAsync(userId);
        if (profile is null || profile.Status != "ACTIVE") return Unauthorized();
        Response.Headers.CacheControl = "no-store";
        return View(new ProfilePageViewModel
        {
            Profile = profile,
            Edit = new UpdateProfileRequest { FullName = profile.FullName, Email = profile.Email }
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile([Bind(Prefix = "Edit")] UpdateProfileRequest request)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var profile = await accounts.GetProfileAsync(userId);
        if (profile is null || profile.Status != "ACTIVE") return Unauthorized();
        if (!ModelState.IsValid)
            return View("Profile", ProfileModel(profile, request));

        var result = await accounts.UpdateProfileAsync(userId, request);
        if (result != UpdateUserResult.Updated)
        {
            ModelState.AddModelError(string.Empty, result == UpdateUserResult.Conflict
                ? "Email đã tồn tại trong hệ thống."
                : "Tài khoản không còn hoạt động.");
            return View("Profile", ProfileModel(profile, request));
        }

        TempData["ProfileUpdateSuccess"] = "Cập nhật thông tin cá nhân thành công.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (!ModelState.IsValid)
            return await ProfileWithPasswordAsync(request);
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();
        var rotatedSession = await auth.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword);
        if (rotatedSession is null)
        {
            ModelState.AddModelError(nameof(request.CurrentPassword), "Mật khẩu hiện tại không đúng hoặc tài khoản không còn hoạt động.");
            return await ProfileWithPasswordAsync(request);
        }
        await HttpContext.SignInAsync("MvcCookie",
            LoginSessionService.CreatePrincipal(rotatedSession),
            LoginSessionService.CreateAuthenticationProperties(rotatedSession));
        TempData["PasswordChangeSuccess"] = "Đổi mật khẩu thành công. Các phiên đăng nhập cũ đã được thu hồi.";
        return RedirectToAction(nameof(Profile));
    }

    private async Task<IActionResult> ProfileWithPasswordAsync(ChangePasswordRequest request)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var profile = await accounts.GetProfileAsync(userId);
        if (profile is null || profile.Status != "ACTIVE") return Unauthorized();
        var model = ProfileModel(profile, new UpdateProfileRequest { FullName = profile.FullName, Email = profile.Email });
        model.CurrentPassword = request.CurrentPassword;
        model.NewPassword = request.NewPassword;
        model.ConfirmPassword = request.ConfirmPassword;
        return View("Profile", model);
    }

    private static ProfilePageViewModel ProfileModel(UserSummary profile, UpdateProfileRequest edit) => new()
    {
        Profile = profile, Edit = edit
    };

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId > 0;
}
