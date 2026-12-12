using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

public class AuthController(AuthService auth, LogoutService logout) : Controller
{
    [HttpGet]
    public IActionResult Login(string? reason)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");
        Response.Headers.CacheControl = "no-store";
        ViewData["SessionExpired"] = reason == "idle";
        return View(new LoginRequest());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (!ModelState.IsValid)
            return View(request);
        var result = await auth.LoginAsync(request.UsernameOrEmail, request.Password);
        if (result is null)
        {
            ModelState.AddModelError(string.Empty, "Thông tin đăng nhập không hợp lệ.");
            return View(request);
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.UserId.ToString()),
            new Claim(ClaimTypes.Name, result.FullName),
            new Claim(ClaimTypes.Role, result.Role),
            new Claim("sid", result.SessionId),
            new Claim("last_activity", DateTimeOffset.UtcNow.ToString("O")),
            new Claim("renew_after", DateTimeOffset.UtcNow.Add(LoginSessionService.RenewInterval).ToString("O"))
        };
        await HttpContext.SignInAsync("MvcCookie",
            new ClaimsPrincipal(new ClaimsIdentity(claims, "MvcCookie")),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = result.ExpiresAt });
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        if (User.Identity?.IsAuthenticated == true)
            await logout.LogoutAsync(User);
        await HttpContext.SignOutAsync("MvcCookie");
        Response.Headers.CacheControl = "no-store";
        return RedirectToAction(nameof(Login));
    }
}
