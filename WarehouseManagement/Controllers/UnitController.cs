using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class UnitController(UnitService units) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateUnitRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (!await units.CreateAsync(request))
            return Conflict("Tên đơn vị tính đã tồn tại.");

        TempData["SuccessMessage"] = "Thêm đơn vị tính thành công.";
        return RedirectToAction("Index", "Category");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateUnitRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await units.UpdateAsync(id, request);
        if (result == UnitWriteResult.NotFound)
            return NotFound();
        if (result == UnitWriteResult.NameConflict)
            return Conflict("Tên đơn vị tính đã tồn tại.");

        TempData["SuccessMessage"] = "Cập nhật đơn vị tính thành công.";
        return RedirectToAction("Index", "Category");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (!await units.DeactivateAsync(id))
            return NotFound();

        TempData["SuccessMessage"] = "Đã ngừng sử dụng đơn vị tính.";
        return RedirectToAction("Index", "Category");
    }
}
