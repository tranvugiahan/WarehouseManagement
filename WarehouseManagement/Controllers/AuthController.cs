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
        ViewData["SessionInvalid"] = reason == "invalid";
        return View(new LoginRequest());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (!ModelState.IsValid)
        {
            request.Password = string.Empty;
            return View(request);
        }
        var result = await auth.LoginAsync(request.UsernameOrEmail, request.Password);
        if (result is null)
        {
            request.Password = string.Empty;
            ModelState.AddModelError(string.Empty, "Thông tin đăng nhập không hợp lệ.");
            return View(request);
        }

        await HttpContext.SignInAsync("MvcCookie",
            LoginSessionService.CreatePrincipal(result),
            LoginSessionService.CreateAuthenticationProperties(result));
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
