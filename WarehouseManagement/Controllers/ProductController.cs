using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class ProductController(
    ProductService products,
    CategoryService categories,
    CatalogService<Unit> units) : Controller
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Categories = await categories.GetAllAsync();
        ViewBag.Units = await units.GetAllAsync();
        return View(await products.GetAllAsync());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromBody] CreateProductRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(new { error = "Thông tin sản phẩm không hợp lệ." });

        var result = await products.CreateAsync(request);
        return result.Error switch
        {
            CreateProductError.DuplicateSkuOrBarcode => Conflict(new { error = "SKU hoặc barcode đã tồn tại." }),
            CreateProductError.CategoryUnavailable => BadRequest(new { error = "Nhóm hàng không tồn tại hoặc đã ngừng sử dụng." }),
            CreateProductError.UnitUnavailable => BadRequest(new { error = "Đơn vị tính không tồn tại hoặc đã ngừng sử dụng." }),
            _ => StatusCode(StatusCodes.Status201Created, new { id = result.Product!.Id })
        };
    }

    [HttpPut]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateProductRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(new { error = "Thông tin sản phẩm không hợp lệ." });

        return await products.UpdateAsync(id, request) switch
        {
            UpdateProductResult.NotFound => NotFound(new { error = "Không tìm thấy sản phẩm." }),
            UpdateProductResult.Inactive => Conflict(new { error = "Chỉ được cập nhật sản phẩm đang hoạt động." }),
            UpdateProductResult.DuplicateSkuOrBarcode => Conflict(new { error = "SKU hoặc barcode đã tồn tại." }),
            UpdateProductResult.CategoryUnavailable => BadRequest(new { error = "Nhóm hàng không tồn tại hoặc đã ngừng sử dụng." }),
            UpdateProductResult.UnitUnavailable => BadRequest(new { error = "Đơn vị tính không tồn tại hoặc đã ngừng sử dụng." }),
            _ => NoContent()
        };
    }

    [HttpDelete]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id) =>
        await products.DeactivateAsync(id) ? NoContent() : NotFound();
}
