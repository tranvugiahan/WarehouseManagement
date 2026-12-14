using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class SupplierController(SupplierService suppliers) : Controller
{
    public async Task<IActionResult> Index() => await ShowIndexAsync(new SupplierPageViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateSupplierRequest request)
    {
        if (ModelState.IsValid)
        {
            if (await suppliers.CreateAsync(request) is not null)
            {
                TempData["SuccessMessage"] = "Thêm nhà cung cấp thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, "Tên nhà cung cấp đã tồn tại.");
        }

        return await ShowIndexAsync(new SupplierPageViewModel
        {
            Create = request,
            ActiveModal = "createSupplierModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateSupplierRequest request)
    {
        if (ModelState.IsValid)
        {
            var result = await suppliers.UpdateAsync(id, request);
            if (result == SupplierWriteResult.Success)
            {
                TempData["SuccessMessage"] = "Cập nhật nhà cung cấp thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, result == SupplierWriteResult.NotFound
                ? "Không tìm thấy nhà cung cấp."
                : "Tên nhà cung cấp đã tồn tại.");
        }

        return await ShowIndexAsync(new SupplierPageViewModel
        {
            Edit = request,
            EditingSupplierId = id,
            ActiveModal = "editSupplierModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var updated = await suppliers.DeactivateAsync(id);
        TempData[updated ? "SuccessMessage" : "ErrorMessage"] =
            updated ? "Đã ngừng sử dụng nhà cung cấp." : "Không tìm thấy nhà cung cấp.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowIndexAsync(SupplierPageViewModel model)
    {
        model.Suppliers = await suppliers.GetAllAsync();
        Response.Headers.CacheControl = "no-store";
        return View("Index", model);
    }
}
