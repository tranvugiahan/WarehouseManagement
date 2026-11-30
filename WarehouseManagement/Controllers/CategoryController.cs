using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class CategoryController(CategoryService categories) : Controller
{
    public async Task<IActionResult> Index()
    {
        Response.Headers.CacheControl = "no-store";
        return View(await categories.GetAllAsync());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromBody] CreateCategoryRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(new { error = "Tên nhóm hàng không được để trống và tối đa 100 ký tự.", field = "name" });

        var created = await categories.CreateAsync(request.Name);
        if (created is null)
            return Conflict(new { error = "Tên nhóm hàng đã tồn tại.", field = "name" });

        Response.Headers.CacheControl = "no-store";
        return StatusCode(StatusCodes.Status201Created, new { created.Id, created.Name, created.Status });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateCategoryRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(new { error = "Thông tin nhóm hàng không hợp lệ.", field = "name" });

        var result = await categories.UpdateAsync(id, request.Name, request.Status);
        Response.Headers.CacheControl = "no-store";
        return result switch
        {
            CategoryWriteResult.NotFound => NotFound(new { error = "Không tìm thấy nhóm hàng." }),
            CategoryWriteResult.NameConflict => Conflict(new { error = "Tên nhóm hàng đã tồn tại.", field = "name" }),
            _ => NoContent()
        };
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var success = await categories.DeactivateAsync(id);
        Response.Headers.CacheControl = "no-store";
        return success ? NoContent() : NotFound(new { error = "Không tìm thấy nhóm hàng." });
    }
}
