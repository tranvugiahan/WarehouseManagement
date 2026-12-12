using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER,EMPLOYEE")]
public class StockTakeController(WarehouseDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? id, string? error)
    {
        var takes = await db.StockTakes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync();
        var categories = await db.Categories.AsNoTracking().Where(x => x.Status == "ACTIVE").OrderBy(x => x.Name).ToListAsync();
        StockTake? selected = null; var lines = new List<StockTakeLineViewModel>();
        if (id.HasValue)
        {
            selected = await db.StockTakes.AsNoTracking().Include(x => x.StockTakeDetails).ThenInclude(x => x.Product).ThenInclude(x => x.Category).SingleOrDefaultAsync(x => x.Id == id.Value);
            if (selected is not null) lines = selected.StockTakeDetails.OrderBy(x => x.Product.Name).Select(x => new StockTakeLineViewModel { ProductId = x.ProductId, Sku = x.Product.Sku, ProductName = x.Product.Name, CategoryName = x.Product.Category.Name, SystemQuantity = x.SystemQuantity, ActualQuantity = x.ActualQuantity }).ToList();
        }
        return View(new StockTakePageViewModel { StockTakes = takes, Categories = categories, Selected = selected, Error = error, Lines = lines });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateStockTakeRequest request)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        var products = await db.Products.AsNoTracking().Where(x => x.Status == "ACTIVE" && (!request.CategoryId.HasValue || x.CategoryId == request.CategoryId)).Select(x => new { x.Id, Quantity = x.Inventory == null ? 0 : x.Inventory.Quantity }).ToListAsync();
        if (products.Count == 0) return RedirectToAction(nameof(Index), new { error = "Không có sản phẩm phù hợp để kiểm kê." });
        var take = new StockTake { Code = $"ST-{DateTime.UtcNow:yyyyMMddHHmmssfff}", CreatedBy = userId, Status = "DRAFT" };
        foreach (var product in products) take.StockTakeDetails.Add(new StockTakeDetail { ProductId = product.Id, SystemQuantity = product.Quantity });
        db.StockTakes.Add(take); await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index), new { id = take.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(UpdateStockTakeRequest request)
    {
        var take = await db.StockTakes.Include(x => x.StockTakeDetails).SingleOrDefaultAsync(x => x.Id == request.StockTakeId);
        if (take is null) return NotFound();
        if (take.Status is not ("DRAFT" or "PENDING")) return RedirectToAction(nameof(Index), new { id = take.Id, error = "Phiếu không còn cho phép nhập số thực tế." });
        foreach (var line in take.StockTakeDetails) if (request.ActualQuantities.TryGetValue(line.ProductId, out var actual)) line.ActualQuantity = actual;
        await db.SaveChangesAsync(); return RedirectToAction(nameof(Index), new { id = take.Id });
    }
}
