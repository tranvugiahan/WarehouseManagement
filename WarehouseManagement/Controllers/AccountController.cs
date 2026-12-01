using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie")]
public class AccountController(AuthService auth) : Controller
{
    public IActionResult Profile() => View(new ChangePasswordRequest());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        if (!ModelState.IsValid)
            return View("Profile", request);
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();
        if (!await auth.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword))
        {
            ModelState.AddModelError(nameof(request.CurrentPassword), "Mật khẩu hiện tại không đúng hoặc tài khoản không còn hoạt động.");
            return View("Profile", request);
        }
        TempData["PasswordChangeSuccess"] = "Đổi mật khẩu thành công.";
        return RedirectToAction(nameof(Profile));
    }
}
