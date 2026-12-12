using System.Security.Claims;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum CreateStockTakeResult { Created, Forbidden, InvalidCategory, NoProducts }
public enum UpdateStockTakeResult { Updated, Forbidden, NotFound, NotDraft, InvalidQuantity }
public enum SubmitStockTakeResult { Submitted, Forbidden, NotFound, NotDraft, Empty, IncompleteQuantities }
public enum ApproveStockTakeResult { Approved, Forbidden, NotFound, NotPending, IncompleteQuantities, InsufficientStock, InventoryUnavailable }
public enum RejectStockTakeResult { Rejected, Forbidden, NotFound, NotPending, InvalidReason }
public enum ReopenStockTakeResult { Reopened, Forbidden, NotFound, NotRejected }

public interface IStockTakeStore
{
    Task<List<StockTakeListItemViewModel>> GetListAsync(StockTakeFilterRequest filter);
    Task<List<Category>> GetActiveCategoriesAsync();
    Task<bool> CategoryIsActiveAsync(int categoryId);
    Task<StockTake?> GetByIdWithDetailsAsync(int id);
    Task<List<StatusHistory>> GetStatusHistoryAsync(int stockTakeId);
    Task<DateTime?> GetApprovedAtAsync(int stockTakeId);
    Task<List<StockTakeAdjustmentMovementViewModel>> GetAdjustmentMovementsAsync(int stockTakeId);
    Task<StockTake?> CreateAsync(int? categoryId, int userId);
    Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(int stockTakeId, IReadOnlyDictionary<int, int?> actualQuantities, int userId);
    Task<SubmitStockTakeResult> SubmitAsync(int stockTakeId, int userId);
    Task<ApproveStockTakeResult> ApproveAsync(int stockTakeId, int userId);
    Task<RejectStockTakeResult> RejectAsync(int stockTakeId, int userId, string reason);
    Task<ReopenStockTakeResult> ReopenAsync(int stockTakeId, int userId);
}

public sealed class StockTakeService(IStockTakeStore store)
{
    public const string InvalidFilterMessage = "Điều kiện lọc phiếu kiểm kê không hợp lệ. Vui lòng kiểm tra lại khoảng thời gian.";

    public static bool CanApprove(ClaimsPrincipal user) =>
        user.IsInRole("ADMIN") || user.IsInRole("MANAGER");

    public static (StockTakeFilterRequest Filter, string? Error) NormalizeFilter(StockTakeFilterRequest? input)
    {
        var normalizedStatus = input?.Status?.Trim().ToUpperInvariant() switch
        {
            OrderStatus.Draft => OrderStatus.Draft,
            OrderStatus.Pending => OrderStatus.Pending,
            OrderStatus.Approved => OrderStatus.Approved,
            OrderStatus.Rejected => OrderStatus.Rejected,
            _ => string.Empty
        };

        var keyword = string.IsNullOrWhiteSpace(input?.Keyword) ? null : input.Keyword.Trim();

        var normalized = new StockTakeFilterRequest
        {
            Status = string.IsNullOrEmpty(normalizedStatus) ? null : normalizedStatus,
            FromDate = input?.FromDate,
            ToDate = input?.ToDate,
            Keyword = keyword
        };

        var error = normalized.FromDate.HasValue && normalized.ToDate.HasValue && normalized.FromDate.Value > normalized.ToDate.Value
            ? AuditLogPolicy.InvalidDateRangeMessage
            : null;

        return (normalized, error);
    }

    public async Task<StockTakePageViewModel> BuildPageAsync(
        int? id,
        StockTakeFilterRequest? filter,
        ClaimsPrincipal user,
        bool hasInvalidFilterInput = false,
        string? error = null,
        string? success = null)
    {
        var (normalizedFilter, rangeError) = NormalizeFilter(filter);
        var filterError = hasInvalidFilterInput ? InvalidFilterMessage : rangeError;
        var hasActiveFilters = !string.IsNullOrEmpty(normalizedFilter.Status)
            || normalizedFilter.FromDate.HasValue
            || normalizedFilter.ToDate.HasValue
            || !string.IsNullOrEmpty(normalizedFilter.Keyword);

        var takes = string.IsNullOrWhiteSpace(filterError)
            ? await store.GetListAsync(normalizedFilter)
            : [];
        var categories = await store.GetActiveCategoriesAsync();

        StockTake? selected = null;
        var lines = new List<StockTakeLineViewModel>();
        var statusHistory = new List<StatusHistory>();
        var adjustmentMovements = new List<StockTakeAdjustmentMovementViewModel>();
        DateTime? selectedApprovedAt = null;
        var summary = new StockTakeSummaryMetrics();
        var pageError = error;

        if (id.HasValue)
        {
            if (id.Value > 0)
                selected = await store.GetByIdWithDetailsAsync(id.Value);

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

                summary = BuildSummary(lines);
                statusHistory = await store.GetStatusHistoryAsync(selected.Id);

                selectedApprovedAt = statusHistory
                    .Where(h => string.Equals(h.NewStatus, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase))
                    .Select(h => (DateTime?)h.ChangedAt)
                    .LastOrDefault()
                    ?? takes.FirstOrDefault(t => t.Id == selected.Id)?.ApprovedAt;

                if (selectedApprovedAt is null &&
                    string.Equals(selected.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase))
                {
                    selectedApprovedAt = await store.GetApprovedAtAsync(selected.Id);
                }

                if (string.Equals(selected.Status, OrderStatus.Approved, StringComparison.OrdinalIgnoreCase))
                {
                    adjustmentMovements = await store.GetAdjustmentMovementsAsync(selected.Id);
                }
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
            SelectedApprovedAt = selectedApprovedAt,
            SelectedSummary = summary,
            Lines = lines,
            StatusHistory = statusHistory,
            AdjustmentMovements = adjustmentMovements,
            Filter = normalizedFilter,
            FilterError = filterError,
            HasActiveFilters = hasActiveFilters,
            CanApprove = CanApprove(user),
            Error = pageError,
            Success = success,
            TodayGmt7 = AuditLogPolicy.TodayGmt7()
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
            if (categoryId.Value <= 0 || !await store.CategoryIsActiveAsync(categoryId.Value))
                return (CreateStockTakeResult.InvalidCategory, null);
        }

        var created = await store.CreateAsync(categoryId, userId);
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

        return await store.UpdateActualQuantitiesAsync(request.StockTakeId, quantities, userId);
    }

    public Task<SubmitStockTakeResult> SubmitAsync(int id, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId))
            return Task.FromResult(SubmitStockTakeResult.Forbidden);

        if (id <= 0)
            return Task.FromResult(SubmitStockTakeResult.NotFound);

        return store.SubmitAsync(id, userId);
    }

    public Task<ApproveStockTakeResult> ApproveAsync(int id, ClaimsPrincipal user)
    {
        if (!TryGetApprover(user, out var userId))
            return Task.FromResult(ApproveStockTakeResult.Forbidden);

        if (id <= 0)
            return Task.FromResult(ApproveStockTakeResult.NotFound);

        return store.ApproveAsync(id, userId);
    }

    public Task<RejectStockTakeResult> RejectAsync(int id, string? reason, ClaimsPrincipal user)
    {
        if (!TryGetApprover(user, out var userId))
            return Task.FromResult(RejectStockTakeResult.Forbidden);

        if (id <= 0)
            return Task.FromResult(RejectStockTakeResult.NotFound);

        var trimmed = reason?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 500)
            return Task.FromResult(RejectStockTakeResult.InvalidReason);

        return store.RejectAsync(id, userId, trimmed);
    }

    public Task<ReopenStockTakeResult> ReopenAsync(int id, ClaimsPrincipal user)
    {
        if (!TryGetUser(user, out var userId))
            return Task.FromResult(ReopenStockTakeResult.Forbidden);

        if (id <= 0)
            return Task.FromResult(ReopenStockTakeResult.NotFound);

        return store.ReopenAsync(id, userId);
    }

    private static StockTakeSummaryMetrics BuildSummary(IReadOnlyList<StockTakeLineViewModel> lines)
    {
        var total = lines.Count;
        var counted = 0;
        var discrepancies = 0;
        var positive = 0;
        var negative = 0;
        var net = 0;

        foreach (var line in lines)
        {
            if (!line.Difference.HasValue)
                continue;

            counted++;
            var diff = line.Difference.Value;
            net += diff;
            if (diff > 0)
            {
                discrepancies++;
                positive++;
            }
            else if (diff < 0)
            {
                discrepancies++;
                negative++;
            }
        }

        return new StockTakeSummaryMetrics
        {
            TotalItems = total,
            CountedItems = counted,
            UncountedItems = total - counted,
            DiscrepancyItems = discrepancies,
            PositiveDiscrepancyItems = positive,
            NegativeDiscrepancyItems = negative,
            NetDifference = net
        };
    }

    private static bool TryGetUser(ClaimsPrincipal user, out int userId)
    {
        userId = 0;
        var hasAllowedRole = user.IsInRole("ADMIN") || user.IsInRole("MANAGER") || user.IsInRole("EMPLOYEE");
        return hasAllowedRole
            && int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId)
            && userId > 0;
    }

    private static bool TryGetApprover(ClaimsPrincipal user, out int userId)
    {
        userId = 0;
        return CanApprove(user)
            && int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId)
            && userId > 0;
    }
}
