using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal sealed class CheckStockTakeStore : IStockTakeStore
{
    public List<Category> Categories { get; set; } =
    [
        new() { Id = 1, Name = "Đồ uống", Status = "ACTIVE" },
        new() { Id = 2, Name = "Thực phẩm khô", Status = "ACTIVE" }
    ];

    public List<(int CategoryId, StockTakePreviewProductViewModel Product)> PreviewProducts { get; set; } =
    [
        (1, new StockTakePreviewProductViewModel { ProductId = 101, Sku = "DRK-001", ProductName = "Nước suối 500ml", CategoryName = "Đồ uống", SystemQuantity = 20 }),
        (2, new StockTakePreviewProductViewModel { ProductId = 102, Sku = "DRY-001", ProductName = "Mì gói hộp", CategoryName = "Thực phẩm khô", SystemQuantity = 15 })
    ];

    public List<StockTake> StockTakes { get; set; } = [];
    public Dictionary<int, List<StatusHistory>> Histories { get; set; } = [];
    public Dictionary<int, List<StockTakeAdjustmentMovementViewModel>> Movements { get; set; } = [];
    public int CreateCallCount { get; private set; }
    public IReadOnlyDictionary<int, int?>? LastCreateQuantities { get; private set; }
    public List<int> DeletedIds { get; } = [];

    public Task<List<StockTakeListItemViewModel>> GetListAsync(StockTakeFilterRequest filter)
    {
        IEnumerable<StockTake> query = StockTakes;
        if (!string.IsNullOrEmpty(filter.Status))
            query = query.Where(x => string.Equals(x.Status, filter.Status, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var kw = filter.Keyword.Trim();
            query = query.Where(x => x.Code.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (x.CreatedByNavigation?.FullName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var items = query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Select(x =>
            {
                var total = x.StockTakeDetails.Count;
                var counted = x.StockTakeDetails.Count(d => d.ActualQuantity.HasValue);
                var diffItems = x.StockTakeDetails.Count(d => d.ActualQuantity.HasValue && d.ActualQuantity.Value != d.SystemQuantity);
                var net = x.StockTakeDetails.Where(d => d.ActualQuantity.HasValue).Sum(d => d.ActualQuantity!.Value - d.SystemQuantity);
                return new StockTakeListItemViewModel
                {
                    Id = x.Id,
                    Code = x.Code,
                    Status = x.Status,
                    CreatedBy = x.CreatedBy,
                    CreatedByName = x.CreatedByNavigation?.FullName ?? $"#{x.CreatedBy}",
                    CreatedAt = x.CreatedAt,
                    ApprovedBy = x.ApprovedBy,
                    ApprovedByName = x.ApprovedByNavigation?.FullName,
                    ApprovedAt = x.Status == OrderStatus.Approved ? x.CreatedAt.AddHours(1) : null,
                    RejectionReason = x.RejectionReason,
                    TotalItems = total,
                    CountedItems = counted,
                    DiscrepancyItems = diffItems,
                    NetDifference = net
                };
            })
            .ToList();

        return Task.FromResult(items);
    }

    public Task<StockTakeStatusCounts> GetStatusCountsAsync(StockTakeFilterRequest filter)
    {
        IEnumerable<StockTake> query = StockTakes;
        if (!string.IsNullOrEmpty(filter.Keyword))
        {
            var kw = filter.Keyword.Trim();
            query = query.Where(x => x.Code.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (x.CreatedByNavigation?.FullName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var list = query.ToList();
        return Task.FromResult(new StockTakeStatusCounts
        {
            All = list.Count,
            Draft = list.Count(x => x.Status == OrderStatus.Draft),
            Pending = list.Count(x => x.Status == OrderStatus.Pending),
            Approved = list.Count(x => x.Status == OrderStatus.Approved),
            Rejected = list.Count(x => x.Status == OrderStatus.Rejected)
        });
    }

    public Task<List<Category>> GetActiveCategoriesAsync() =>
        Task.FromResult(Categories.Where(c => c.Status == "ACTIVE").ToList());

    public Task<bool> CategoryIsActiveAsync(int categoryId) =>
        Task.FromResult(Categories.Any(c => c.Id == categoryId && c.Status == "ACTIVE"));

    public Task<List<StockTakePreviewProductViewModel>> GetPreviewProductsAsync(int? categoryId) =>
        Task.FromResult(PreviewProducts
            .Where(p => !categoryId.HasValue || p.CategoryId == categoryId.Value)
            .Select(p => p.Product)
            .ToList());

    public Task<StockTake?> GetByIdWithDetailsAsync(int id) =>
        Task.FromResult(StockTakes.FirstOrDefault(x => x.Id == id));

    public Task<List<StatusHistory>> GetStatusHistoryAsync(int stockTakeId) =>
        Task.FromResult(Histories.TryGetValue(stockTakeId, out var list) ? list : []);

    public Task<DateTime?> GetApprovedAtAsync(int stockTakeId) =>
        Task.FromResult<DateTime?>(null);

    public Task<List<StockTakeAdjustmentMovementViewModel>> GetAdjustmentMovementsAsync(int stockTakeId) =>
        Task.FromResult(Movements.TryGetValue(stockTakeId, out var list) ? list : []);

    public Task<StockTake?> CreateAsync(int? categoryId, int userId, IReadOnlyDictionary<int, int?>? actualQuantities = null)
    {
        CreateCallCount++;
        LastCreateQuantities = actualQuantities;
        var matched = PreviewProducts
            .Where(p => !categoryId.HasValue || p.CategoryId == categoryId.Value)
            .Select(p => p.Product)
            .ToList();
        if (matched.Count == 0)
            return Task.FromResult<StockTake?>(null);

        var nextId = StockTakes.Count == 0 ? 1 : StockTakes.Max(x => x.Id) + 1;
        var created = new StockTake
        {
            Id = nextId,
            Code = $"ST-20261212000{nextId}",
            Status = OrderStatus.Draft,
            CreatedBy = userId,
            CreatedByNavigation = new User { Id = userId, FullName = "Người lập kiểm kê", Username = "creator" },
            CreatedAt = new DateTime(2026, 12, 12, 10, 0, 0),
            StockTakeDetails = matched.Select(m => new StockTakeDetail
            {
                StockTakeId = nextId,
                ProductId = m.ProductId,
                SystemQuantity = m.SystemQuantity,
                ActualQuantity = actualQuantities is not null && actualQuantities.TryGetValue(m.ProductId, out var q) ? q : null,
                Product = new Product
                {
                    Id = m.ProductId,
                    Sku = m.Sku,
                    Name = m.ProductName,
                    Category = new Category { Name = m.CategoryName }
                }
            }).ToList()
        };
        StockTakes.Add(created);
        return Task.FromResult<StockTake?>(created);
    }

    public Task<UpdateStockTakeResult> UpdateActualQuantitiesAsync(int stockTakeId, IReadOnlyDictionary<int, int?> actualQuantities, int userId)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(UpdateStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Draft) return Task.FromResult(UpdateStockTakeResult.NotDraft);
        foreach (var line in take.StockTakeDetails)
        {
            if (actualQuantities.TryGetValue(line.ProductId, out var val))
                line.ActualQuantity = val;
        }
        return Task.FromResult(UpdateStockTakeResult.Updated);
    }

    public Task<SubmitStockTakeResult> SubmitAsync(int stockTakeId, int userId)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(SubmitStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Draft) return Task.FromResult(SubmitStockTakeResult.NotDraft);
        if (take.StockTakeDetails.Count == 0) return Task.FromResult(SubmitStockTakeResult.Empty);
        if (take.StockTakeDetails.Any(d => d.ActualQuantity is null)) return Task.FromResult(SubmitStockTakeResult.IncompleteQuantities);
        take.Status = OrderStatus.Pending;
        return Task.FromResult(SubmitStockTakeResult.Submitted);
    }

    public Task<ApproveStockTakeResult> ApproveAsync(int stockTakeId, int userId)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(ApproveStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Pending) return Task.FromResult(ApproveStockTakeResult.NotPending);
        take.Status = OrderStatus.Approved;
        take.ApprovedBy = userId;
        return Task.FromResult(ApproveStockTakeResult.Approved);
    }

    public Task<RejectStockTakeResult> RejectAsync(int stockTakeId, int userId, string reason)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(RejectStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Pending) return Task.FromResult(RejectStockTakeResult.NotPending);
        take.Status = OrderStatus.Rejected;
        take.RejectionReason = reason;
        return Task.FromResult(RejectStockTakeResult.Rejected);
    }

    public Task<ReopenStockTakeResult> ReopenAsync(int stockTakeId, int userId)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(ReopenStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Rejected) return Task.FromResult(ReopenStockTakeResult.NotRejected);
        take.Status = OrderStatus.Draft;
        return Task.FromResult(ReopenStockTakeResult.Reopened);
    }

    public Task<DeleteStockTakeResult> DeleteDraftAsync(int stockTakeId, int userId)
    {
        var take = StockTakes.FirstOrDefault(x => x.Id == stockTakeId);
        if (take is null) return Task.FromResult(DeleteStockTakeResult.NotFound);
        if (take.Status != OrderStatus.Draft) return Task.FromResult(DeleteStockTakeResult.NotDraft);
        if (take.CreatedBy != userId && userId != 1 && userId != 3)
            return Task.FromResult(DeleteStockTakeResult.Forbidden);
        StockTakes.Remove(take);
        DeletedIds.Add(stockTakeId);
        return Task.FromResult(DeleteStockTakeResult.Deleted);
    }
}

internal static class StockTakeChecks
{
    public static CheckStockTakeStore CreateSampleStore()
    {
        var creator = new User { Id = 2, FullName = "Nhân viên kho", Username = "employee" };
        var approver = new User { Id = 1, FullName = "Quản trị hệ thống", Username = "admin" };
        var drinkCat = new Category { Id = 1, Name = "Đồ uống", Status = "ACTIVE" };
        var dryCat = new Category { Id = 2, Name = "Thực phẩm khô", Status = "ACTIVE" };
        var prod1 = new Product { Id = 101, Sku = "DRK-001", Name = "Nước suối 500ml", CategoryId = 1, Category = drinkCat, Status = "ACTIVE" };
        var prod2 = new Product { Id = 102, Sku = "DRY-001", Name = "Mì gói hộp", CategoryId = 2, Category = dryCat, Status = "ACTIVE" };

        var store = new CheckStockTakeStore
        {
            StockTakes =
            [
                new StockTake
                {
                    Id = 10, Code = "ST-20261212080001", Status = OrderStatus.Pending, CreatedBy = 2,
                    CreatedByNavigation = creator, CreatedAt = new DateTime(2026, 12, 12, 8, 0, 0),
                    StockTakeDetails =
                    [
                        new StockTakeDetail { StockTakeId = 10, ProductId = 101, Product = prod1, SystemQuantity = 20, ActualQuantity = 18 },
                        new StockTakeDetail { StockTakeId = 10, ProductId = 102, Product = prod2, SystemQuantity = 15, ActualQuantity = 15 }
                    ]
                },
                new StockTake
                {
                    Id = 11, Code = "ST-20261212090002", Status = OrderStatus.Draft, CreatedBy = 2,
                    CreatedByNavigation = creator, CreatedAt = new DateTime(2026, 12, 12, 9, 0, 0),
                    StockTakeDetails =
                    [
                        new StockTakeDetail { StockTakeId = 11, ProductId = 101, Product = prod1, SystemQuantity = 20, ActualQuantity = null }
                    ]
                },
                new StockTake
                {
                    Id = 12, Code = "ST-20261212093003", Status = OrderStatus.Rejected, CreatedBy = 2,
                    CreatedByNavigation = creator, CreatedAt = new DateTime(2026, 12, 12, 9, 30, 0),
                    RejectionReason = "Chưa kiểm đủ khu vực kệ B",
                    StockTakeDetails =
                    [
                        new StockTakeDetail { StockTakeId = 12, ProductId = 101, Product = prod1, SystemQuantity = 20, ActualQuantity = 19 }
                    ]
                },
                new StockTake
                {
                    Id = 13, Code = "ST-20261212100004", Status = OrderStatus.Approved, CreatedBy = 2,
                    CreatedByNavigation = creator, ApprovedBy = 1, ApprovedByNavigation = approver,
                    CreatedAt = new DateTime(2026, 12, 12, 10, 0, 0),
                    StockTakeDetails =
                    [
                        new StockTakeDetail { StockTakeId = 13, ProductId = 101, Product = prod1, SystemQuantity = 20, ActualQuantity = 20 }
                    ]
                }
            ]
        };

        return store;
    }

    public static async Task RunAsync()
    {
        var store = CreateSampleStore();
        var service = new StockTakeService(store);
        var admin = MakeUser(1, "ADMIN");
        var manager = MakeUser(3, "MANAGER");
        var employee = MakeUser(2, "EMPLOYEE");

        // 1. PreviewProducts is read-only (does not create DB draft) and validates category
        var controller = new StockTakeController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = admin } }
        };

        var previewAll = await controller.PreviewProducts(null) as JsonResult;
        Require(previewAll?.Value is not null && store.CreateCallCount == 0,
            "PreviewProducts should return JSON without creating a stock take.");

        var previewBadCategory = await controller.PreviewProducts(999);
        Require(previewBadCategory is BadRequestObjectResult && store.CreateCallCount == 0,
            "PreviewProducts should return 400 for inactive or missing category.");

        var previewZeroCategory = await controller.PreviewProducts(0);
        Require(previewZeroCategory is BadRequestObjectResult && store.CreateCallCount == 0,
            "PreviewProducts should return 400 for non-positive categoryId.");

        // 2. Detail endpoint validates id and sets CanApprove per role
        Require(await controller.Detail(0) is BadRequestObjectResult,
            "Detail should return 400 for non-positive id.");
        Require(await controller.Detail(9999) is NotFoundObjectResult,
            "Detail should return 404 for unknown id.");

        var adminDetailResult = await controller.Detail(10) as PartialViewResult;
        var adminDetailModel = adminDetailResult?.Model as StockTakeDetailViewModel;
        Require(adminDetailResult?.ViewName == "~/Views/StockTake/Partials/_StockTakeDetailContent.cshtml" &&
            adminDetailModel is not null && adminDetailModel.CanApprove && adminDetailModel.Summary.DiscrepancyItems == 1,
            "Detail for Admin did not return expected partial view with CanApprove=true.");

        controller.ControllerContext.HttpContext.User = employee;
        var empDetailResult = await controller.Detail(10) as PartialViewResult;
        var empDetailModel = empDetailResult?.Model as StockTakeDetailViewModel;
        Require(empDetailModel is not null && !empDetailModel.CanApprove,
            "Detail for Employee must have CanApprove=false.");

        // 3. BuildPageAsync populates status counts across statuses even when filtered to PENDING
        var filteredPage = await service.BuildPageAsync(10, new StockTakeFilterRequest { Status = OrderStatus.Pending }, manager);
        Require(filteredPage.StockTakes.Count == 1 &&
            filteredPage.StatusCounts.All == 4 &&
            filteredPage.StatusCounts.Pending == 1 &&
            filteredPage.StatusCounts.Draft == 1 &&
            filteredPage.StatusCounts.Approved == 1 &&
            filteredPage.StatusCounts.Rejected == 1 &&
            filteredPage.SelectedDetail?.StockTake.Id == 10 &&
            filteredPage.CanApprove,
            "BuildPageAsync did not preserve status counts and selected detail.");

        // 4. Create validates negative quantities before writing, and supports optional ActualQuantities
        var badCreate = await service.CreateAsync(new CreateStockTakeRequest
        {
            CategoryId = 1,
            ActualQuantities = new Dictionary<int, int?> { [101] = -2 }
        }, employee);
        Require(badCreate.Result == CreateStockTakeResult.InvalidQuantity && store.CreateCallCount == 0,
            "CreateAsync accepted negative actual quantity.");

        var goodCreate = await service.CreateAsync(new CreateStockTakeRequest
        {
            CategoryId = 1,
            ActualQuantities = new Dictionary<int, int?> { [101] = 19 }
        }, employee);
        Require(goodCreate.Result == CreateStockTakeResult.Created &&
            goodCreate.StockTake is not null &&
            goodCreate.StockTake.StockTakeDetails.Single().ActualQuantity == 19 &&
            store.CreateCallCount == 1,
            "CreateAsync did not persist optional initial actual quantities.");

        // 5. RBAC & BR-07 on Approve / Reject
        Require(await service.ApproveAsync(10, employee) == ApproveStockTakeResult.Forbidden,
            "Employee was allowed to approve stock take.");
        Require(await service.RejectAsync(10, "Lý do", employee) == RejectStockTakeResult.Forbidden,
            "Employee was allowed to reject stock take.");
        Require(await service.RejectAsync(10, "   ", admin) == RejectStockTakeResult.InvalidReason,
            "Blank reject reason was accepted.");
        Require(await service.RejectAsync(10, new string('a', 501), manager) == RejectStockTakeResult.InvalidReason,
            "Overlong reject reason (>500 chars) was accepted.");

        // 6. Draft deletion is owner/manager controlled and rejects every non-draft status.
        Require(await service.DeleteDraftAsync(11, employee) == DeleteStockTakeResult.Deleted &&
            store.DeletedIds.Contains(11),
            "The draft creator could not delete their own stock take draft.");
        foreach (var status in new[] { OrderStatus.Pending, OrderStatus.Approved, OrderStatus.Rejected })
        {
            var candidate = new StockTake { Id = 100 + store.StockTakes.Count, Code = $"ST-{status}", Status = status, CreatedBy = 2 };
            store.StockTakes.Add(candidate);
            Require(await service.DeleteDraftAsync(candidate.Id, employee) == DeleteStockTakeResult.NotDraft,
                $"A {status} stock take was incorrectly deletable.");
        }
        var foreignDraft = new StockTake { Id = 200, Code = "ST-FOREIGN", Status = OrderStatus.Draft, CreatedBy = 2 };
        store.StockTakes.Add(foreignDraft);
        Require(await service.DeleteDraftAsync(200, MakeUser(4, "EMPLOYEE")) == DeleteStockTakeResult.Forbidden,
            "An employee deleted another employee's draft.");
        Require(await service.DeleteDraftAsync(200, manager) == DeleteStockTakeResult.Deleted,
            "A manager could not delete a stock take draft.");

        var stockTakeIndexHtml = File.ReadAllText(Path.Combine("WarehouseManagement", "Views", "StockTake", "Index.cshtml"));
        var stockTakeDetailHtml = File.ReadAllText(Path.Combine("WarehouseManagement", "Views", "StockTake", "Partials", "_StockTakeDetailContent.cshtml"));
        Require(stockTakeIndexHtml.Contains("data-row-action-dropdown") &&
            stockTakeIndexHtml.Contains("asp-action=\"Delete\"") &&
            stockTakeDetailHtml.Contains("id=\"deleteStockTakeBtn\"") &&
            stockTakeDetailHtml.Contains("AntiForgeryToken"),
            "StockTake draft delete menu/form is missing from the index or detail partial.");

        controller.ControllerContext.HttpContext.User = manager;
        var deleteResult = await controller.Delete(200);
        Require(deleteResult is NotFoundResult,
            "Deleting an already deleted draft should return not found.");

        Console.WriteLine("PASS: StockTake modal endpoints, draft deletion, status guards, and RBAC checks");
    }

    private static ClaimsPrincipal MakeUser(int id, string role) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, id.ToString()),
        new Claim(ClaimTypes.Role, role)
    ], "test"));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
