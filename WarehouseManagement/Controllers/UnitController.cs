using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class UnitController(UnitService units, CategoryService categories) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateUnitRequest request)
    {
        if (ModelState.IsValid)
        {
            if (await units.CreateAsync(request))
            {
                TempData["SuccessMessage"] = "Thêm đơn vị tính thành công.";
                return RedirectToAction("Index", "Category", new { tab = "units" });
            }
            ModelState.AddModelError(string.Empty, "Tên đơn vị tính đã tồn tại.");
        }

        return await ShowUnitsIndexAsync(new CategoryPageViewModel
        {
            CreateUnit = request,
            ActiveTab = "units",
            ActiveModal = "createUnitModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateUnitRequest request)
    {
        if (ModelState.IsValid)
        {
            var result = await units.UpdateAsync(id, request);
            if (result == UnitWriteResult.Success)
            {
                TempData["SuccessMessage"] = "Cập nhật đơn vị tính thành công.";
                return RedirectToAction("Index", "Category", new { tab = "units" });
            }
            ModelState.AddModelError(string.Empty, result == UnitWriteResult.NotFound
                ? "Không tìm thấy đơn vị tính."
                : "Tên đơn vị tính đã tồn tại.");
        }

        return await ShowUnitsIndexAsync(new CategoryPageViewModel
        {
            EditUnit = request,
            EditingUnitId = id,
            ActiveTab = "units",
            ActiveModal = "editUnitModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var updated = await units.DeactivateAsync(id);
        TempData[updated ? "SuccessMessage" : "ErrorMessage"] =
            updated ? "Đã ngừng sử dụng đơn vị tính." : "Không tìm thấy đơn vị tính.";
        return RedirectToAction("Index", "Category", new { tab = "units" });
    }

    private async Task<IActionResult> ShowUnitsIndexAsync(CategoryPageViewModel model)
    {
        model.Categories = await categories.GetAllAsync();
        model.Units = await units.GetAllAsync();
        Response.Headers.CacheControl = "no-store";
        return View("~/Views/Category/Index.cshtml", model);
    }
}
