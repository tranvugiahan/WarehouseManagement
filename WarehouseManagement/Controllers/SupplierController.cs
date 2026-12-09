using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class SupplierController(SupplierService suppliers) : Controller
{
    public async Task<IActionResult> Index() => View(await suppliers.GetAllAsync());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateSupplierRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        await suppliers.CreateAsync(request);
        TempData["SuccessMessage"] = "Thêm nhà cung cấp thành công.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateSupplierRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (!await suppliers.UpdateAsync(id, request))
            return NotFound();

        TempData["SuccessMessage"] = "Cập nhật nhà cung cấp thành công.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!await suppliers.DeactivateAsync(id))
            return NotFound();

        TempData["SuccessMessage"] = "Đã ngừng sử dụng nhà cung cấp.";
        return RedirectToAction(nameof(Index));
    }
}
