using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed class StockTakeLineViewModel
{
    public int ProductId { get; init; }
    public string Sku { get; init; } = "";
    public string ProductName { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public int SystemQuantity { get; init; }
    public int? ActualQuantity { get; set; }
    public int? Difference => ActualQuantity.HasValue ? ActualQuantity.Value - SystemQuantity : null;
}

public sealed class StockTakeListItemViewModel
{
    public int Id { get; init; }
    public string Code { get; init; } = "";
    public string Status { get; init; } = "";
    public int CreatedBy { get; init; }
    public bool CanManage { get; set; }
    public string CreatedByName { get; init; } = "";
    public DateTime CreatedAt { get; init; }
    public int? ApprovedBy { get; init; }
    public string? ApprovedByName { get; init; }
    public DateTime? ApprovedAt { get; init; }
    public string? RejectionReason { get; init; }
    public int TotalItems { get; init; }
    public int CountedItems { get; init; }
    public int DiscrepancyItems { get; init; }
    public int NetDifference { get; init; }
}

public sealed class StockTakeAdjustmentMovementViewModel
{
    public long Id { get; init; }
    public int ProductId { get; init; }
    public string Sku { get; init; } = "";
    public string ProductName { get; init; } = "";
    public int Quantity { get; init; }
    public int QuantityBefore { get; init; }
    public int QuantityAfter { get; init; }
    public string CreatedByName { get; init; } = "";
    public DateTime CreatedAt { get; init; }
}

public sealed class StockTakeSummaryMetrics
{
    public int TotalItems { get; init; }
    public int CountedItems { get; init; }
    public int UncountedItems { get; init; }
    public int DiscrepancyItems { get; init; }
    public int PositiveDiscrepancyItems { get; init; }
    public int NegativeDiscrepancyItems { get; init; }
    public int NetDifference { get; init; }
    public bool AllCounted => TotalItems > 0 && UncountedItems == 0;
}

public sealed class StockTakePreviewProductViewModel
{
    public int ProductId { get; init; }
    public string Sku { get; init; } = "";
    public string ProductName { get; init; } = "";
    public string CategoryName { get; init; } = "";
    public int SystemQuantity { get; init; }
}

public sealed class StockTakeDetailViewModel
{
    public StockTake StockTake { get; init; } = null!;
    public DateTime? ApprovedAt { get; init; }
    public StockTakeSummaryMetrics Summary { get; init; } = new();
    public List<StockTakeLineViewModel> Lines { get; init; } = [];
    public IReadOnlyList<StatusHistory> StatusHistory { get; init; } = [];
    public IReadOnlyList<StockTakeAdjustmentMovementViewModel> AdjustmentMovements { get; init; } = [];
    public bool CanApprove { get; init; }
    public bool CanManage { get; init; }
    public string? FeedbackSuccess { get; init; }
    public string? FeedbackError { get; init; }
}

public sealed class StockTakeStatusCounts
{
    public int All { get; init; }
    public int Draft { get; init; }
    public int Pending { get; init; }
    public int Approved { get; init; }
    public int Rejected { get; init; }
}

public sealed class StockTakePageViewModel
{
    public IReadOnlyList<StockTakeListItemViewModel> StockTakes { get; init; } = [];
    public int TotalCount { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public StockTakeStatusCounts StatusCounts { get; init; } = new();
    public IReadOnlyList<Category> Categories { get; init; } = [];
    public StockTake? Selected { get; init; }
    public DateTime? SelectedApprovedAt { get; init; }
    public StockTakeSummaryMetrics SelectedSummary { get; init; } = new();
    public List<StockTakeLineViewModel> Lines { get; init; } = [];
    public IReadOnlyList<StatusHistory> StatusHistory { get; init; } = [];
    public IReadOnlyList<StockTakeAdjustmentMovementViewModel> AdjustmentMovements { get; init; } = [];
    public StockTakeDetailViewModel? SelectedDetail { get; init; }
    public StockTakeFilterRequest Filter { get; init; } = new();
    public string? FilterError { get; init; }
    public bool HasActiveFilters { get; init; }
    public bool CanApprove { get; init; }
    public string? Error { get; init; }
    public string? Success { get; init; }
    public DateOnly TodayGmt7 { get; init; }
}
