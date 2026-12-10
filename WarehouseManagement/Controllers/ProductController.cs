using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER")]
public class ProductController(ProductService products, CategoryService categories, CatalogService<Unit> units) : Controller
{
    public async Task<IActionResult> Index() => await ShowIndexAsync(new ProductPageViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Create")] CreateProductRequest request)
    {
        if (ModelState.IsValid)
        {
            var result = await products.CreateAsync(request);
            if (result.Error == CreateProductError.None)
            {
                TempData["SuccessMessage"] = "Thêm sản phẩm thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, result.Error switch
            {
                CreateProductError.CategoryUnavailable => "Nhóm hàng không tồn tại hoặc đã ngừng sử dụng.",
                CreateProductError.UnitUnavailable => "Đơn vị tính không tồn tại hoặc đã ngừng sử dụng.",
                _ => "SKU hoặc barcode đã tồn tại."
            });
        }
        return await ShowIndexAsync(new ProductPageViewModel { Create = request, ActiveModal = "createProductModal" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, [Bind(Prefix = "Edit")] UpdateProductRequest request)
    {
        if (ModelState.IsValid)
        {
            var result = await products.UpdateAsync(id, request);
            if (result == UpdateProductResult.Updated)
            {
                TempData["SuccessMessage"] = "Cập nhật sản phẩm thành công.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, result switch
            {
                UpdateProductResult.NotFound => "Không tìm thấy sản phẩm.",
                UpdateProductResult.Inactive => "Chỉ được cập nhật sản phẩm đang hoạt động.",
                UpdateProductResult.CategoryUnavailable => "Nhóm hàng không tồn tại hoặc đã ngừng sử dụng.",
                UpdateProductResult.UnitUnavailable => "Đơn vị tính không tồn tại hoặc đã ngừng sử dụng.",
                _ => "SKU hoặc barcode đã tồn tại."
            });
        }
        return await ShowIndexAsync(new ProductPageViewModel
        {
            Edit = request, EditingProductId = id, ActiveModal = "editProductModal"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id)
    {
        var updated = await products.DeactivateAsync(id);
        TempData[updated ? "SuccessMessage" : "ErrorMessage"] =
            updated ? "Đã ngừng kinh doanh sản phẩm." : "Không tìm thấy sản phẩm.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id)
    {
        var updated = await products.ActivateAsync(id);
        TempData[updated ? "SuccessMessage" : "ErrorMessage"] =
            updated ? "Đã kinh doanh trở lại sản phẩm." : "Không tìm thấy sản phẩm.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowIndexAsync(ProductPageViewModel model)
    {
        model.Categories = await categories.GetAllAsync();
        model.Units = await units.GetAllAsync();
        model.Products = await products.GetAllAsync();
        return View("Index", model);
    }
}
