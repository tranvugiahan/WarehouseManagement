using System.Security.Claims;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum CreateStockTakeResult { Created, Forbidden, InvalidCategory, NoProducts }
public enum UpdateStockTakeResult { Updated, Forbidden, NotFound, NotDraft, InvalidQuantity }

public sealed class StockTakeService(StockTakeRepository repository)
{
    public async Task<StockTakePageViewModel> BuildPageAsync(int? id, string? error = null, string? success = null)
    {
        var takes = await repository.GetAllAsync();
        var categories = await repository.GetActiveCategoriesAsync();
        StockTake? selected = null;
        var lines = new List<StockTakeLineViewModel>();
        var pageError = error;

        if (id.HasValue)
        {
            if (id.Value > 0)
                selected = await repository.GetByIdWithDetailsAsync(id.Value);

            if (selected is not null)
            {
                lines = selected.StockTakeDetails
                    .OrderBy(x => x.Product.Name)
                    .ThenBy(x => x.Product.Sku)
                    .Select(x => new StockTakeLineViewModel
                    {
                        ProductId = x.ProductId,
                        Sku = x.Product.Sku,
                        ProductName = x.Product.Name,
                        CategoryName = x.Product.Category?.Name ?? string.Empty,
                        SystemQuantity = x.SystemQuantity,
                        ActualQuantity = x.ActualQuantity
                    })
                    .ToList();
            }
            else if (string.IsNullOrWhiteSpace(pageError))
            {
                pageError = "Không tìm thấy phiếu kiểm kê.";
            }
        }

        return new StockTakePageViewModel
        {
            StockTakes = takes,
            Categories = categories,
            Selected = selected,
            Error = pageError,
            Success = success,
            Lines = lines
        };
    }

    public async Task<(CreateStockTakeResult Result, StockTake? StockTake)> CreateAsync(
        CreateStockTakeRequest? request,
        ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId))
            return (CreateStockTakeResult.Forbidden, null);

        var categoryId = request?.CategoryId;
        if (categoryId.HasValue)
        {
            if (categoryId.Value <= 0 || !await repository.CategoryIsActiveAsync(categoryId.Value))
                return (CreateStockTakeResult.InvalidCategory, null);
        }

        var created = await repository.CreateAsync(categoryId, userId);
        return created is null
            ? (CreateStockTakeResult.NoProducts, null)
            : (CreateStockTakeResult.Created, created);
    }

    public async Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(
        UpdateStockTakeRequest? request,
        ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId))
            return UpdateStockTakeResult.Forbidden;

        if (request is null || request.StockTakeId <= 0)
            return UpdateStockTakeResult.NotFound;

        var quantities = request.ActualQuantities ?? [];
        if (quantities.Values.Any(v => v is < 0))
            return UpdateStockTakeResult.InvalidQuantity;

        return await repository.UpdateActualQuantitiesAsync(request.StockTakeId, quantities, userId);
    }

    private static bool TryGetUser(ClaimsPrincipal user, out int userId)
    {
        userId = 0;
        var hasAllowedRole = user.IsInRole("ADMIN") || user.IsInRole("MANAGER") || user.IsInRole("EMPLOYEE");
        return hasAllowedRole
            && int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId)
            && userId > 0;
    }
}
