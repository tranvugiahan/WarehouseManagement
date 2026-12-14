using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class CategoryController(CategoryService categories, UnitService units) : Controller
{
    public async Task<IActionResult> Index(string? tab = null) =>
        await ShowIndexAsync(new CategoryPageViewModel
        {
            ActiveTab = string.Equals(tab, "units", StringComparison.OrdinalIgnoreCase) ? "units" : "categories"
        });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateCategoryRequest request)
    {
        if (ModelState.IsValid)
        {
            var created = await categories.CreateAsync(request.Name, request.Status);
            if (created is not null)
            {
                TempData["SuccessMessage"] = "Thêm nhóm hàng thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, "Tên nhóm hàng đã tồn tại.");
        }

        return await ShowIndexAsync(new CategoryPageViewModel
        {
            Create = request,
            ActiveModal = "createCategoryModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateCategoryRequest request)
    {
        if (ModelState.IsValid)
        {
            var result = await categories.UpdateAsync(id, request.Name, request.Status);
            if (result == CategoryWriteResult.Success)
            {
                TempData["SuccessMessage"] = "Cập nhật nhóm hàng thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, result == CategoryWriteResult.NotFound
                ? "Không tìm thấy nhóm hàng."
                : "Tên nhóm hàng đã tồn tại.");
        }

        return await ShowIndexAsync(new CategoryPageViewModel
        {
            Edit = request,
            EditingCategoryId = id,
            ActiveModal = "editCategoryModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var updated = await categories.DeactivateAsync(id);
        TempData[updated ? "SuccessMessage" : "ErrorMessage"] =
            updated ? "Đã ngừng sử dụng nhóm hàng." : "Không tìm thấy nhóm hàng.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowIndexAsync(CategoryPageViewModel model)
    {
        model.Categories = await categories.GetAllAsync();
        model.Units = await units.GetAllAsync();
        Response.Headers.CacheControl = "no-store";
        return View("Index", model);
    }
}
