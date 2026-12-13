using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WarehouseManagement.AppData.Repositories;
using WarehouseManagement.Controllers;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;
using WarehouseManagement.Services;

internal static class OrderActionChecks
{
    public static async Task RunAsync()
    {
        await CheckDashboardChartsAsync();
        await CheckActionButtonsAndModalsAcrossAllThreeScreensAsync();
        await CheckApproveRejectReopenCancelFlowsAndReasonPreservationAsync();
        await CheckOrderDetailEndpointAndRbacAsync();
        await CheckOneStepOrderCreateAndRollbackAsync();
        Console.WriteLine("PASS: Order approval/reject/reopen/cancel, detail modal & 1-step create checks (BL18-07, BL19-06)");
    }

    private static async Task CheckDashboardChartsAsync()
    {
        var inventory = new CheckInventoryStore();
        var dashboard = new ChartDashboardStore();
        await using var host = await StartHostAsync(new FakeActionOrderStore(), dashboard, inventory);

        foreach (var role in new[] { "ADMIN", "MANAGER", "EMPLOYEE" })
        {
            dashboard.HasOrders = true;
            inventory.Rows = InventoryChecks.SampleRows();
            using var client = host.CreateClient();
            async Task<string> LoadAsync() => WebUtility.HtmlDecode(await GetStringAsAsync(client, "/Home/Index", 10, role));
            var html = await LoadAsync();
            var bell = Regex.Match(html, @"id=""notificationMenu""[\s\S]*?</summary>").Value;
            Require(bell.Contains("<svg") && bell.Contains("/Notification/Summary") && bell.Contains("/Notification/Stream"),
                $"{role} needs a visible bell without external fonts or a nonzero badge.");
            var privileged = role != "EMPLOYEE";
            Require(html.Contains("data-admin-overview") == (role == "ADMIN") &&
                html.Contains("data-damaged-overview") == privileged && html.Contains("₫") == privileged &&
                html.Contains("data-personal-tasks") == !privileged, $"{role} dashboard scope mismatch.");
            var columns = Regex.Matches(html, @"class=""dashboard-column (\w+)""[\s\S]*?<strong>(\d+)</strong>\s*<span style=""height: ([\d.]+)%""")
                .Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)).ToList();
            // Damaged exports are the largest flow only when visible to the current role.
            Require(privileged
                ? columns.SequenceEqual([("import", "40", "50"), ("delivery", "20", "25"), ("damaged", "80", "100")])
                : columns.SequenceEqual([("import", "40", "100"), ("delivery", "20", "50")]),
                $"{role} dashboard monthly quantities or column scale mismatch.");

            // The largest category by value is the smaller one by quantity.
            var slices = StockSlices(html, role);
            Require(slices.Count == 2, $"{role} expected two stock categories.");
            decimal first = privileged ? 100m * 1_230_000 / 1_330_000 : 100m * 25 / 40;
            CheckSlice(slices[0], first, 0, role);
            CheckSlice(slices[1], 100 - first, -first, role);

            // Eight equal groups should show six named slices and a combined quarter.
            inventory.Rows = Enumerable.Range(1, 8).Select(id => new VInventoryStatus
            {
                ProductId = id, CategoryId = id, CategoryName = $"Nhóm {id}", Quantity = 1, StockValue = 100m
            }).ToList();
            var grouped = await LoadAsync();
            var groupedSlices = StockSlices(grouped, role);
            Require(groupedSlices.Count == 7 && grouped.Contains("Nhóm khác"), $"{role} missing grouped stock.");
            CheckSlice(groupedSlices[^1], 25, -75, role);

            dashboard.HasOrders = false;
            inventory.Rows = [];
            var empty = await LoadAsync();
            Require(!empty.Contains("dashboard-columns") && empty.Contains("Chưa có số lượng nhập xuất được duyệt") &&
                !empty.Contains("dashboard-donut") && empty.Contains("Chưa có dữ liệu tồn kho theo nhóm hàng"),
                $"{role} missing empty chart messages or displayed charts without data.");

            inventory.Rows = [new VInventoryStatus { CategoryName = "Hàng hết tồn", Quantity = 0, StockValue = 0m }];
            var zero = await LoadAsync();
            Require(!zero.Contains("dashboard-donut") && zero.Contains("Hàng hết tồn") &&
                zero.Contains(privileged ? "Tổng giá trị tồn kho bằng 0" : "Kho hiện không có hàng tồn"),
                $"{role} zero stock should keep the category without drawing a donut.");
        }
        Console.WriteLine("PASS: Dashboard monthly flows, stock shares and empty states for all three roles");
    }

    private static List<XElement> StockSlices(string html, string role)
    {
        var donut = Regex.Match(html, @"<svg class=""dashboard-donut""[\s\S]*?</svg>").Value;
        Require(donut.Length > 0 && html.Contains("dashboard-legend"), $"{role} missing stock chart or legend.");
        return XElement.Parse(donut).Elements("circle").ToList();
    }

    private static void CheckSlice(XElement slice, decimal share, decimal offset, string role)
    {
        var dash = ((string?)slice.Attribute("stroke-dasharray") ?? "").Split(' ');
        Require((string?)slice.Attribute("pathLength") == "100" && dash.Length == 2 && dash[1] == "100" &&
            decimal.TryParse(dash[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var actualShare) &&
            (decimal?)slice.Attribute("stroke-dashoffset") is decimal actualOffset &&
            Math.Abs(actualShare - share) < 0.0001m && Math.Abs(actualOffset - offset) < 0.0001m,
            $"{role} incorrect stock share or offset for {slice}.");
    }

    private static async Task CheckActionButtonsAndModalsAcrossAllThreeScreensAsync()
    {
        var store = new FakeActionOrderStore();
        await using var host = await StartHostAsync(store);

        // 1. ImportOrder/Index for ADMIN and MANAGER
        foreach (var role in new[] { "ADMIN", "MANAGER" })
        {
            using var client = host.CreateClient();
            var html = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ImportOrder/Index", 10, role));

            // Keep BL45 export buttons & BL20 history link
            Require(html.Contains("data-import-export-actions=\"true\"") && html.Contains("/ImportOrder/StatusHistory/"),
                $"{role} ImportOrder/Index lost BL45 export actions or BL20 status history link.");

            // Modals rendered with Reject & Cancel actions
            Require(html.Contains("id=\"orderRejectModal\"") && html.Contains("action=\"/ImportOrder/Reject\"") &&
                    html.Contains("id=\"orderCancelModal\"") && html.Contains("action=\"/ImportOrder/Cancel\""),
                $"{role} ImportOrder/Index missing Reject or Cancel modal.");

            var draftRow = ExtractRow(html, "PN-DRAFT");
            var pendingRow = ExtractRow(html, "PN-PENDING");
            var approvedRow = ExtractRow(html, "PN-APPROVED");
            var rejectedRow = ExtractRow(html, "PN-REJECTED");
            var cancelledRow = ExtractRow(html, "PN-CANCELLED");

            // PENDING row: Approve primary button + Reject in overflow menu only
            Require(pendingRow.Contains("class=\"row-actions\"") &&
                    pendingRow.Contains("data-row-action-dropdown") &&
                    pendingRow.Contains("/ImportOrder/Approve/2") && pendingRow.Contains("openRejectOrderModal(this)") &&
                    !pendingRow.Contains("/ImportOrder/Reopen/") && !pendingRow.Contains("openCancelOrderModal(this)"),
                $"{role} ImportOrder PENDING row action buttons mismatch.");

            // REJECTED row: Reopen only
            Require(rejectedRow.Contains("/ImportOrder/Reopen/4") &&
                    !rejectedRow.Contains("/ImportOrder/Approve/") && !rejectedRow.Contains("openRejectOrderModal(this)") &&
                    !rejectedRow.Contains("openCancelOrderModal(this)"),
                $"{role} ImportOrder REJECTED row action buttons mismatch.");

            // APPROVED row: Cancel only
            Require(approvedRow.Contains("openCancelOrderModal(this)") &&
                    !approvedRow.Contains("/ImportOrder/Approve/") && !approvedRow.Contains("openRejectOrderModal(this)") &&
                    !approvedRow.Contains("/ImportOrder/Reopen/"),
                $"{role} ImportOrder APPROVED row action buttons mismatch.");

            // DRAFT & CANCELLED rows: none of Approve/Reject/Reopen/Cancel
            foreach (var row in new[] { draftRow, cancelledRow })
            {
                Require(!row.Contains("/ImportOrder/Approve/") && !row.Contains("openRejectOrderModal(this)") &&
                        !row.Contains("/ImportOrder/Reopen/") && !row.Contains("openCancelOrderModal(this)"),
                    $"{role} ImportOrder DRAFT/CANCELLED row leaked lifecycle action button.");
            }
        }

        // 2. ImportOrder/Index for EMPLOYEE: no Approve, Reject, Cancel, or modals; YES Reopen on REJECTED
        {
            using var client = host.CreateClient();
            var html = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ImportOrder/Index", 20, "EMPLOYEE"));
            Require(!html.Contains("id=\"orderRejectModal\"") && !html.Contains("id=\"orderCancelModal\"") &&
                    !html.Contains("/ImportOrder/Approve/") && !html.Contains("openRejectOrderModal(this)") &&
                    !html.Contains("openCancelOrderModal(this)"),
                "EMPLOYEE saw privileged Approve/Reject/Cancel controls on ImportOrder/Index.");

            var rejectedRow = ExtractRow(html, "PN-REJECTED");
            Require(rejectedRow.Contains("/ImportOrder/Reopen/4"),
                "EMPLOYEE did not see Reopen button on REJECTED ImportOrder.");
        }

        // 3. ExportOrder/Index (DELIVERY) for ADMIN, MANAGER, and EMPLOYEE
        foreach (var role in new[] { "ADMIN", "MANAGER" })
        {
            using var client = host.CreateClient();
            var html = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Index", 10, role));

            Require(html.Contains("data-export-order-export-actions=\"true\"") && html.Contains("/ExportOrder/StatusHistory/"),
                $"{role} ExportOrder/Index lost BL45 export actions or BL20 status history link.");
            Require(html.Contains("id=\"orderRejectModal\"") && html.Contains("action=\"/ExportOrder/Reject\"") &&
                    html.Contains("id=\"orderCancelModal\"") && html.Contains("action=\"/ExportOrder/Cancel\""),
                $"{role} ExportOrder/Index missing Reject or Cancel modal.");

            var pendingRow = ExtractRow(html, "PX-PENDING");
            var approvedRow = ExtractRow(html, "PX-APPROVED");
            var rejectedRow = ExtractRow(html, "PX-REJECTED");
            var draftRow = ExtractRow(html, "PX-DRAFT");
            var cancelledRow = ExtractRow(html, "PX-CANCELLED");

            Require(pendingRow.Contains("/ExportOrder/Approve/12") && pendingRow.Contains("openRejectOrderModal(this)") &&
                    !pendingRow.Contains("openCancelOrderModal(this)"),
                $"{role} ExportOrder/Index PENDING row action buttons mismatch.");
            Require(rejectedRow.Contains("/ExportOrder/Reopen/14") && !rejectedRow.Contains("openCancelOrderModal(this)"),
                $"{role} ExportOrder/Index REJECTED row missing Reopen.");
            Require(approvedRow.Contains("openCancelOrderModal(this)") && !approvedRow.Contains("/ExportOrder/Approve/") &&
                    !approvedRow.Contains("openRejectOrderModal(this)") && !approvedRow.Contains("/ExportOrder/Reopen/"),
                $"{role} ExportOrder/Index APPROVED row action buttons mismatch.");
            foreach (var row in new[] { draftRow, cancelledRow })
            {
                Require(!row.Contains("/ExportOrder/Approve/") && !row.Contains("openRejectOrderModal(this)") &&
                        !row.Contains("/ExportOrder/Reopen/") && !row.Contains("openCancelOrderModal(this)"),
                    $"{role} ExportOrder/Index DRAFT/CANCELLED row leaked lifecycle action button.");
            }
        }
        {
            using var client = host.CreateClient();
            var html = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Index", 20, "EMPLOYEE"));
            Require(!html.Contains("id=\"orderRejectModal\"") && !html.Contains("id=\"orderCancelModal\"") &&
                    !html.Contains("/ExportOrder/Approve/") && !html.Contains("openRejectOrderModal(this)") &&
                    !html.Contains("openCancelOrderModal(this)"),
                "EMPLOYEE saw privileged Approve/Reject/Cancel controls on ExportOrder/Index.");
            var rejectedRow = ExtractRow(html, "PX-REJECTED");
            Require(rejectedRow.Contains("/ExportOrder/Reopen/14"),
                "EMPLOYEE did not see Reopen button on REJECTED Delivery ExportOrder.");
        }

        // 4. ExportOrder/Damaged for ADMIN & MANAGER (EMPLOYEE gets 403)
        {
            using var empClient = host.CreateClient();
            var empResp = await SendAsAsync(empClient, HttpMethod.Get, "/ExportOrder/Damaged", 20, "EMPLOYEE");
            Require(empResp.StatusCode == HttpStatusCode.Forbidden, "EMPLOYEE was not blocked on ExportOrder/Damaged.");
        }
        foreach (var role in new[] { "ADMIN", "MANAGER" })
        {
            using var client = host.CreateClient();
            var html = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Damaged", 10, role));

            Require(html.Contains("data-damaged-export-actions=\"true\"") && html.Contains("/ExportOrder/StatusHistory/"),
                $"{role} ExportOrder/Damaged lost BL45 export actions or BL20 status history link.");
            Require(html.Contains("id=\"orderRejectModal\"") && html.Contains("action=\"/ExportOrder/Reject\"") &&
                    html.Contains("id=\"orderCancelModal\"") && html.Contains("action=\"/ExportOrder/Cancel\""),
                $"{role} ExportOrder/Damaged missing Reject or Cancel modal.");

            var pendingRow = ExtractRow(html, "PH-PENDING");
            var approvedRow = ExtractRow(html, "PH-APPROVED");
            var rejectedRow = ExtractRow(html, "PH-REJECTED");
            var draftRow = ExtractRow(html, "PH-DRAFT");
            var cancelledRow = ExtractRow(html, "PH-CANCELLED");

            Require(pendingRow.Contains("/ExportOrder/Approve/22") && pendingRow.Contains("openRejectOrderModal(this)") &&
                    !pendingRow.Contains("openCancelOrderModal(this)"),
                $"{role} ExportOrder/Damaged PENDING row action buttons mismatch.");
            Require(rejectedRow.Contains("/ExportOrder/Reopen/24") && !rejectedRow.Contains("openCancelOrderModal(this)"),
                $"{role} ExportOrder/Damaged REJECTED row missing Reopen.");
            Require(approvedRow.Contains("openCancelOrderModal(this)") && !approvedRow.Contains("/ExportOrder/Approve/") &&
                    !approvedRow.Contains("openRejectOrderModal(this)") && !approvedRow.Contains("/ExportOrder/Reopen/"),
                $"{role} ExportOrder/Damaged APPROVED row action buttons mismatch.");
            foreach (var row in new[] { draftRow, cancelledRow })
            {
                Require(!row.Contains("/ExportOrder/Approve/") && !row.Contains("openRejectOrderModal(this)") &&
                        !row.Contains("/ExportOrder/Reopen/") && !row.Contains("openCancelOrderModal(this)"),
                    $"{role} ExportOrder/Damaged DRAFT/CANCELLED row leaked lifecycle action button.");
            }
        }
    }

    private static async Task CheckApproveRejectReopenCancelFlowsAndReasonPreservationAsync()
    {
        var store = new FakeActionOrderStore();
        await using var host = await StartHostAsync(store);

        // Manager client with cookie container (preserves TempData cookie across redirect!)
        using var managerClient = host.CreateClient();
        using var employeeClient = host.CreateClient();

        // Get antiforgery tokens for each user
        var mgrImportHtml = await GetStringAsAsync(managerClient, "/ImportOrder/Index", 10, "MANAGER");
        var mgrToken = ExtractToken(mgrImportHtml);
        var empImportHtml = await GetStringAsAsync(employeeClient, "/ImportOrder/Index", 20, "EMPLOYEE");
        var empToken = ExtractToken(empImportHtml);
        Require(empImportHtml.Contains("id=\"notificationMenu\"") && empImportHtml.Contains("/Notification/Summary"),
            "Header bell or summary URL missing.");
        using var anonymous = host.CreateClient();
        Require((await anonymous.GetAsync("/Notification/Summary")).StatusCode == HttpStatusCode.Unauthorized &&
            (await anonymous.GetAsync("/Notification/Stream")).StatusCode == HttpStatusCode.Unauthorized,
            "Notifications accessible without authentication.");
        using var summary = await SendAsAsync(employeeClient, HttpMethod.Get, "/Notification/Summary", 20, "EMPLOYEE");
        Require(summary.IsSuccessStatusCode && summary.Headers.CacheControl?.NoStore == true &&
            (await summary.Content.ReadAsStringAsync()).Contains("\"totalCount\":0"), "Invalid empty summary.");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Notification/Stream");
        request.Headers.Add("X-Test-UserId", "10");
        request.Headers.Add("X-Test-Role", "MANAGER");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await managerClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Require(response.Content.Headers.ContentType?.MediaType == "text/event-stream", "Missing SSE response.");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Require(await reader.ReadLineAsync(timeout.Token) == "retry: 5000" &&
            await reader.ReadLineAsync(timeout.Token) == "event: ready" &&
            await reader.ReadLineAsync(timeout.Token) == "data: {\"version\":0}" &&
            await reader.ReadLineAsync(timeout.Token) == "", "Stream did not initialize.");

        // A. Employee cannot POST Approve, Reject, Cancel, or Damaged Reopen
        Require((await PostAsAsync(employeeClient, "/ImportOrder/Approve/2", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken })).StatusCode == HttpStatusCode.Forbidden,
            "Employee could POST /ImportOrder/Approve.");
        Require((await PostAsAsync(employeeClient, "/ImportOrder/Reject", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken, ["id"] = "2", ["reason"] = "Test" })).StatusCode == HttpStatusCode.Forbidden,
            "Employee could POST /ImportOrder/Reject.");
        Require((await PostAsAsync(employeeClient, "/ImportOrder/Cancel", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken, ["id"] = "3", ["reason"] = "Test" })).StatusCode == HttpStatusCode.Forbidden,
            "Employee could POST /ImportOrder/Cancel.");
        Require((await PostAsAsync(employeeClient, "/ExportOrder/Reopen/24", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken })).StatusCode == HttpStatusCode.Forbidden,
            "Employee could POST /ExportOrder/Reopen for DAMAGED order.");

        // B. Employee CAN reopen REJECTED Import and Delivery Export
        var empReopenImport = await PostAsAsync(employeeClient, "/ImportOrder/Reopen/4", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken });
        Require(await reader.ReadLineAsync(timeout.Token) == "event: notifications-changed" &&
            (await reader.ReadLineAsync(timeout.Token))!.Contains("\"version\":1"), "Reopen did not notify manager.");
        response.Dispose();
        Require(empReopenImport.StatusCode == HttpStatusCode.Found && empReopenImport.Headers.Location?.OriginalString == "/ImportOrder",
            $"Employee reopen import did not redirect cleanly: {empReopenImport.StatusCode} {empReopenImport.Headers.Location}");
        var afterEmpReopen = WebUtility.HtmlDecode(await GetStringAsAsync(employeeClient, "/ImportOrder/Index", 20, "EMPLOYEE"));
        Require(afterEmpReopen.Contains("Đã trả phiếu nhập PN-REJECTED về Nháp."),
            "Reopen import success banner missing.");

        var empReopenDelivery = await PostAsAsync(employeeClient, "/ExportOrder/Reopen/14", 20, "EMPLOYEE", new() { ["__RequestVerificationToken"] = empToken });
        Require(empReopenDelivery.StatusCode == HttpStatusCode.Found && empReopenDelivery.Headers.Location?.OriginalString == "/ExportOrder",
            "Employee reopen delivery did not redirect to /ExportOrder.");

        // C. Manager Approve Import succeeds, Approve Export blocked by insufficient stock shows clear error
        var mgrApproveImport = await PostAsAsync(managerClient, "/ImportOrder/Approve/2", 10, "MANAGER", new() { ["__RequestVerificationToken"] = mgrToken });
        Require(mgrApproveImport.StatusCode == HttpStatusCode.Found, "Manager approve import did not redirect.");
        var afterApproveImport = WebUtility.HtmlDecode(await GetStringAsAsync(managerClient, "/ImportOrder/Index", 10, "MANAGER"));
        Require(afterApproveImport.Contains("Đã duyệt phiếu nhập PN-PENDING."), "Import approve success banner missing.");

        store.NextExportApproveResult = ApproveOrderResult.InsufficientStock;
        var mgrApproveExportFail = await PostAsAsync(managerClient, "/ExportOrder/Approve/12", 10, "MANAGER", new() { ["__RequestVerificationToken"] = mgrToken });
        Require(mgrApproveExportFail.StatusCode == HttpStatusCode.Found && mgrApproveExportFail.Headers.Location?.OriginalString == "/ExportOrder",
            "Export approve insufficient stock did not redirect to /ExportOrder.");
        var afterApproveExportFail = WebUtility.HtmlDecode(await GetStringAsAsync(managerClient, "/ExportOrder/Index", 10, "MANAGER"));
        Require(afterApproveExportFail.Contains("Không đủ tồn kho khả dụng để duyệt phiếu xuất PX-PENDING"),
            "Export approve insufficient stock error banner missing.");

        // D. Reject & Cancel enforce missing antiforgery (400) and blank reason (400) for ADMIN & MANAGER
        foreach (var path in new[] { "/ImportOrder/Reject", "/ExportOrder/Reject", "/ImportOrder/Cancel", "/ExportOrder/Cancel" })
        {
            var missingToken = await PostAsAsync(managerClient, path, 10, "MANAGER", new() { ["id"] = "2", ["reason"] = "Lý do hợp lệ" });
            Require(missingToken.StatusCode == HttpStatusCode.BadRequest, $"{path} accepted missing antiforgery token.");
        }
        var blankReject = await PostAsAsync(managerClient, "/ImportOrder/Reject", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "2",
            ["reason"] = "   "
        });
        Require(blankReject.StatusCode == HttpStatusCode.BadRequest, "Blank reject reason did not return 400.");
        var blankExportReject = await PostAsAsync(managerClient, "/ExportOrder/Reject", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "12",
            ["reason"] = "   "
        });
        Require(blankExportReject.StatusCode == HttpStatusCode.BadRequest, "Blank export reject reason did not return 400.");

        // E. Reject backend failure (NotPending) preserves entered reason in restoreOrderAction payload & shows error banner
        store.NextRejectResult = RejectOrderResult.NotPending;
        var enteredRejectReason = "Sai đơn giá lô hàng cần kiểm tra lại";
        var failedReject = await PostAsAsync(managerClient, "/ImportOrder/Reject", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "2",
            ["reason"] = enteredRejectReason
        });
        Require(failedReject.StatusCode == HttpStatusCode.Found, "Failed reject did not redirect.");
        var afterFailedReject = WebUtility.HtmlDecode(await GetStringAsAsync(managerClient, "/ImportOrder/Index", 10, "MANAGER"));
        var restoredReject = ExtractRestoreOrderAction(afterFailedReject);
        Require(restoredReject.Action == "reject" &&
                restoredReject.OrderId == 2 &&
                restoredReject.OrderCode == "PN-PENDING" &&
                restoredReject.Reason == enteredRejectReason &&
                restoredReject.Error == "Chỉ phiếu Chờ duyệt mới được từ chối (PN-PENDING)." &&
                afterFailedReject.Contains("Chỉ phiếu Chờ duyệt mới được từ chối (PN-PENDING)."),
            "Failed reject did not preserve entered reason or error message.");

        // F. Cancel blank reason -> 400 BadRequest
        var blankCancel = await PostAsAsync(managerClient, "/ImportOrder/Cancel", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "3",
            ["reason"] = ""
        });
        Require(blankCancel.StatusCode == HttpStatusCode.BadRequest, "Blank cancel reason did not return 400.");

        // G. Cancel blocked by negative stock on Import preserves entered reason & shows clear error
        store.NextCancelResult = CancelOrderResult.InsufficientStock;
        var enteredCancelReason = "Nhà cung cấp thu hồi toàn bộ lô hàng";
        var failedCancel = await PostAsAsync(managerClient, "/ImportOrder/Cancel", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "3",
            ["reason"] = enteredCancelReason
        });
        Require(failedCancel.StatusCode == HttpStatusCode.Found, "Failed cancel did not redirect.");
        var afterFailedCancel = WebUtility.HtmlDecode(await GetStringAsAsync(managerClient, "/ImportOrder/Index", 10, "MANAGER"));
        var restoredCancel = ExtractRestoreOrderAction(afterFailedCancel);
        Require(restoredCancel.Action == "cancel" &&
                restoredCancel.OrderId == 3 &&
                restoredCancel.OrderCode == "PN-APPROVED" &&
                restoredCancel.Reason == enteredCancelReason &&
                restoredCancel.Error == "Không thể hủy phiếu nhập PN-APPROVED vì tồn kho sau hoàn tác sẽ âm." &&
                afterFailedCancel.Contains("Không thể hủy phiếu nhập PN-APPROVED vì tồn kho sau hoàn tác sẽ âm."),
            "Failed cancel did not preserve entered reason or negative-stock error message.");

        // H. Cancel succeeded on Damaged Export redirects to /ExportOrder/Damaged with success message
        store.NextCancelResult = CancelOrderResult.Cancelled;
        var cancelDamaged = await PostAsAsync(managerClient, "/ExportOrder/Cancel", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken,
            ["id"] = "23",
            ["reason"] = "Lập nhầm biên bản hủy"
        });
        Require(cancelDamaged.StatusCode == HttpStatusCode.Found &&
                cancelDamaged.Headers.Location?.OriginalString == "/ExportOrder/Damaged",
            $"Cancel damaged did not redirect to /ExportOrder/Damaged: {cancelDamaged.Headers.Location}");
        var afterCancelDamaged = WebUtility.HtmlDecode(await GetStringAsAsync(managerClient, "/ExportOrder/Damaged", 10, "MANAGER"));
        Require(afterCancelDamaged.Contains("Đã hủy phiếu xuất PH-APPROVED và hoàn tác tồn kho."),
            "Damaged cancel success message missing.");

        // I. Reopen succeeded on Damaged Export redirects to /ExportOrder/Damaged
        var reopenDamaged = await PostAsAsync(managerClient, "/ExportOrder/Reopen/24", 10, "MANAGER", new()
        {
            ["__RequestVerificationToken"] = mgrToken
        });
        Require(reopenDamaged.StatusCode == HttpStatusCode.Found &&
                reopenDamaged.Headers.Location?.OriginalString == "/ExportOrder/Damaged",
            $"Reopen damaged did not redirect to /ExportOrder/Damaged: {reopenDamaged.Headers.Location}");
    }

    private static async Task CheckOrderDetailEndpointAndRbacAsync()
    {
        var dbName = "order-detail-checks-" + Guid.NewGuid().ToString("N");
        await using (var seed = CreateInMemoryOrderDb(dbName))
        {
            seed.Units.Add(new Unit { Id = 1, Name = "Thùng", Status = "ACTIVE" });
            seed.Categories.Add(new Category { Id = 1, Name = "Đồ uống", Status = "ACTIVE" });
            seed.Suppliers.Add(new Supplier { Id = 1, Name = "NCC Minh Long", Status = "ACTIVE" });
            seed.Users.AddRange(
                new User { Id = 10, Username = "mgr", FullName = "Nguyễn Quản Lý", Email = "mgr@local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" },
                new User { Id = 20, Username = "emp", FullName = "Trần Nhân Viên", Email = "emp@local", PasswordHash = "x", Role = "EMPLOYEE", Status = "ACTIVE" }
            );
            seed.Products.AddRange(
                new Product { Id = 1, Sku = "MILK-01", Name = "Sữa tươi 1L", CategoryId = 1, UnitId = 1, CostPrice = 25000m, ExportPrice = 32000m, HasExpiry = true, Status = "ACTIVE" },
                new Product { Id = 2, Sku = "BOX-02", Name = "Thùng giấy", CategoryId = 1, UnitId = 1, CostPrice = 10000m, ExportPrice = 15000m, HasExpiry = false, Status = "ACTIVE" }
            );
            seed.ImportOrders.Add(new ImportOrder
            {
                Id = 101,
                Code = "PN-DET-101",
                SupplierId = 1,
                CreatedBy = 20,
                ImportDate = new DateOnly(2026, 6, 15),
                Status = OrderStatus.Pending,
                CreatedAt = new DateTime(2026, 6, 15, 9, 30, 0),
                ImportOrderDetails =
                [
                    new ImportOrderDetail
                    {
                        Id = 1001,
                        ProductId = 1,
                        Quantity = 4,
                        UnitPrice = 25000m,
                        ManufacturingDate = new DateOnly(2026, 5, 1),
                        ExpiryDate = new DateOnly(2026, 11, 1)
                    }
                ]
            });
            seed.ExportOrders.AddRange(
                new ExportOrder
                {
                    Id = 201,
                    Code = "PX-DET-201",
                    Type = "DELIVERY",
                    Destination = "Chi nhánh Quận 1",
                    CreatedBy = 20,
                    ExportDate = new DateOnly(2026, 6, 16),
                    Status = OrderStatus.Approved,
                    ApprovedBy = 10,
                    CreatedAt = new DateTime(2026, 6, 16, 10, 0, 0),
                    ExportOrderDetails =
                    [
                        new ExportOrderDetail { Id = 2001, ProductId = 2, Quantity = 3, UnitPrice = 15000m }
                    ]
                },
                new ExportOrder
                {
                    Id = 202,
                    Code = "PH-DET-202",
                    Type = "DAMAGE",
                    Reason = "Hư hại do ngập nước",
                    CreatedBy = 10,
                    ExportDate = new DateOnly(2026, 6, 17),
                    Status = OrderStatus.Cancelled,
                    CreatedAt = new DateTime(2026, 6, 17, 11, 0, 0),
                    ExportOrderDetails =
                    [
                        new ExportOrderDetail { Id = 2002, ProductId = 1, Quantity = 2, UnitPrice = 32000m }
                    ]
                },
                new ExportOrder
                {
                    Id = 203,
                    Code = "PH-DET-203",
                    Type = "EXPIRED",
                    Reason = "Quá hạn sử dụng",
                    CreatedBy = 10,
                    ExportDate = new DateOnly(2026, 6, 18),
                    Status = OrderStatus.Pending,
                    CreatedAt = new DateTime(2026, 6, 18, 12, 0, 0),
                    ExportOrderDetails =
                    [
                        new ExportOrderDetail { Id = 2003, ProductId = 1, Quantity = 1, UnitPrice = 32000m }
                    ]
                }
            );
            seed.StatusHistories.AddRange(
                new StatusHistory { Id = 1, DocumentType = "IMPORT_ORDER", DocumentId = 101, OldStatus = OrderStatus.Draft, NewStatus = OrderStatus.Pending, ChangedBy = 20, ChangedAt = new DateTime(2026, 6, 15, 9, 35, 0) },
                new StatusHistory { Id = 2, DocumentType = "EXPORT_ORDER", DocumentId = 202, OldStatus = OrderStatus.Approved, NewStatus = OrderStatus.Cancelled, Reason = "Lập nhầm biên bản", ChangedBy = 10, ChangedAt = new DateTime(2026, 6, 17, 15, 0, 0) }
            );
            await seed.SaveChangesAsync();
        }

        await using var host = await StartRealRepositoryHostAsync(dbName);
        using var client = host.CreateClient();

        // Anonymous blocked (401)
        Require((await client.GetAsync("/ImportOrder/Detail/101")).StatusCode == HttpStatusCode.Unauthorized,
            "Anonymous accessed /ImportOrder/Detail/101.");
        Require((await client.GetAsync("/ExportOrder/Detail/201")).StatusCode == HttpStatusCode.Unauthorized,
            "Anonymous accessed /ExportOrder/Detail/201.");

        // ImportOrder/Detail/101 as MANAGER -> shows lines, SKU, unit, NSX/HSD, history tab, Approve & Reject buttons
        var mgrImpHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ImportOrder/Detail/101", 10, "MANAGER"));
        Require(mgrImpHtml.Contains("PN-DET-101") &&
                mgrImpHtml.Contains("NCC Minh Long") &&
                mgrImpHtml.Contains("Sữa tươi 1L") &&
                mgrImpHtml.Contains("MILK-01") &&
                mgrImpHtml.Contains("Thùng") &&
                mgrImpHtml.Contains("01/05/2026") &&
                mgrImpHtml.Contains("01/11/2026") &&
                mgrImpHtml.Contains("data-order-detail-tab=\"lines\"") &&
                mgrImpHtml.Contains("data-order-detail-tab=\"history\"") &&
                mgrImpHtml.Contains("/ImportOrder/Approve/101") &&
                mgrImpHtml.Contains("data-detail-action=\"reject\""),
            "MANAGER ImportOrder/Detail/101 missing lines, expiry dates, tabs, or Approve/Reject controls.");

        // ImportOrder/Detail/101 as EMPLOYEE -> NO Approve/Reject buttons on PENDING
        var empImpHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ImportOrder/Detail/101", 20, "EMPLOYEE"));
        Require(empImpHtml.Contains("Sữa tươi 1L") &&
                !empImpHtml.Contains("/ImportOrder/Approve/101") &&
                !empImpHtml.Contains("data-detail-action=\"reject\"") &&
                empImpHtml.Contains("/ImportOrder/Copy/101"),
            "EMPLOYEE ImportOrder/Detail/101 leaked privileged actions or missed Copy action.");

        // ExportOrder/Detail/201 (DELIVERY APPROVED) -> EMPLOYEE can view lines, NO Cancel; MANAGER sees Cancel + Copy
        var empDelHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Detail/201", 20, "EMPLOYEE"));
        Require(empDelHtml.Contains("PX-DET-201") &&
                empDelHtml.Contains("Chi nhánh Quận 1") &&
                empDelHtml.Contains("Thùng giấy") &&
                !empDelHtml.Contains("data-detail-action=\"cancel\"") &&
                empDelHtml.Contains("/ExportOrder/Copy/201"),
            "EMPLOYEE ExportOrder/Detail/201 mismatch.");

        var mgrDelHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Detail/201", 10, "MANAGER"));
        Require(mgrDelHtml.Contains("data-detail-action=\"cancel\"") && mgrDelHtml.Contains("/ExportOrder/Copy/201"),
            "MANAGER ExportOrder/Detail/201 missing Cancel or Copy action.");

        // ExportOrder/Detail for DAMAGE (202) and EXPIRED (203) -> EMPLOYEE MUST get 403 Forbidden!
        Require((await SendAsAsync(client, HttpMethod.Get, "/ExportOrder/Detail/202", 20, "EMPLOYEE")).StatusCode == HttpStatusCode.Forbidden,
            "EMPLOYEE was not forbidden (403) on DAMAGE ExportOrder/Detail/202.");
        Require((await SendAsAsync(client, HttpMethod.Get, "/ExportOrder/Detail/203", 20, "EMPLOYEE")).StatusCode == HttpStatusCode.Forbidden,
            "EMPLOYEE was not forbidden (403) on EXPIRED ExportOrder/Detail/203.");

        // MANAGER can view DAMAGE (with cancel reason from status_history) and EXPIRED (with Approve/Reject)
        var mgrDmgHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Detail/202", 10, "MANAGER"));
        Require(mgrDmgHtml.Contains("PH-DET-202") &&
                mgrDmgHtml.Contains("Xuất hư hỏng") &&
                mgrDmgHtml.Contains("Hư hại do ngập nước") &&
                mgrDmgHtml.Contains("Lập nhầm biên bản") &&
                mgrDmgHtml.Contains("Sữa tươi 1L"),
            "MANAGER DAMAGE ExportOrder/Detail/202 missing reason, cancel reason, or product line.");

        var mgrExpHtml = WebUtility.HtmlDecode(await GetStringAsAsync(client, "/ExportOrder/Detail/203", 10, "MANAGER"));
        Require(mgrExpHtml.Contains("PH-DET-203") &&
                mgrExpHtml.Contains("Xuất hết hạn") &&
                mgrExpHtml.Contains("/ExportOrder/Approve/203") &&
                mgrExpHtml.Contains("data-detail-action=\"reject\""),
            "MANAGER EXPIRED ExportOrder/Detail/203 missing Approve/Reject controls.");

        // Missing or invalid ID -> 404 / 400
        Require((await SendAsAsync(client, HttpMethod.Get, "/ImportOrder/Detail/9999", 10, "MANAGER")).StatusCode == HttpStatusCode.NotFound,
            "Missing ImportOrder/Detail did not return 404.");
        Require((await SendAsAsync(client, HttpMethod.Get, "/ExportOrder/Detail/0", 10, "MANAGER")).StatusCode == HttpStatusCode.BadRequest,
            "Invalid ExportOrder/Detail/0 did not return 400.");
    }

    private static async Task CheckOneStepOrderCreateAndRollbackAsync()
    {
        var dbName = "order-create-onestep-" + Guid.NewGuid().ToString("N");
        await using (var seed = CreateInMemoryOrderDb(dbName))
        {
            seed.Units.Add(new Unit { Id = 1, Name = "Cái", Status = "ACTIVE" });
            seed.Categories.Add(new Category { Id = 1, Name = "Chung", Status = "ACTIVE" });
            seed.Suppliers.Add(new Supplier { Id = 1, Name = "NCC Chuẩn", Status = "ACTIVE" });
            seed.Users.AddRange(
                new User { Id = 10, Username = "mgr", FullName = "Quản Lý", Email = "m@local", PasswordHash = "x", Role = "MANAGER", Status = "ACTIVE" },
                new User { Id = 20, Username = "emp", FullName = "Nhân Viên", Email = "e@local", PasswordHash = "x", Role = "EMPLOYEE", Status = "ACTIVE" }
            );
            seed.Products.AddRange(
                new Product { Id = 1, Sku = "P-ACT", Name = "Sản phẩm thường", CategoryId = 1, UnitId = 1, CostPrice = 10000m, ExportPrice = 20000m, HasExpiry = false, Status = "ACTIVE" },
                new Product { Id = 2, Sku = "P-EXP", Name = "Sản phẩm có HSD", CategoryId = 1, UnitId = 1, CostPrice = 15000m, ExportPrice = 25000m, HasExpiry = true, Status = "ACTIVE" },
                new Product { Id = 3, Sku = "P-OFF", Name = "Sản phẩm ngừng KD", CategoryId = 1, UnitId = 1, CostPrice = 5000m, ExportPrice = 8000m, HasExpiry = false, Status = "INACTIVE" }
            );
            seed.Inventories.AddRange(
                new Inventory { ProductId = 1, Quantity = 10 },
                new Inventory { ProductId = 2, Quantity = 5 }
            );
            await seed.SaveChangesAsync();
        }

        var manager = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "10"),
            new Claim(ClaimTypes.Role, "MANAGER"),
            new Claim(ClaimTypes.Name, "mgr")
        ], "test"));
        var employee = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "20"),
            new Claim(ClaimTypes.Role, "EMPLOYEE"),
            new Claim(ClaimTypes.Name, "emp")
        ], "test"));

        await using (var db = CreateInMemoryOrderDb(dbName))
        {
            var service = new OrderService(new OrderRepository(db));
            var today = new DateOnly(2026, 6, 20);

            // 1. Import 1-step: Save Draft with details
            var impDraftRes = await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-1STEP-DRAFT",
                SupplierId = 1,
                ImportDate = today,
                SubmitAfterCreate = false,
                Details =
                [
                    new AddImportDetailRequest { ProductId = 1, Quantity = 3, UnitPrice = 10000m },
                    new AddImportDetailRequest { ProductId = 2, Quantity = 2, UnitPrice = 15000m, ManufacturingDate = new DateOnly(2026, 1, 1), ExpiryDate = new DateOnly(2026, 12, 31) }
                ]
            }, employee);
            Require(impDraftRes == CreateOrderResult.Created, $"1-step import draft failed: {impDraftRes}");
            var impDraft = await db.ImportOrders.Include(o => o.ImportOrderDetails).SingleAsync(o => o.Code == "PN-1STEP-DRAFT");
            Require(impDraft.Status == OrderStatus.Draft && impDraft.ImportOrderDetails.Count == 2,
                "1-step import draft did not save status DRAFT and 2 detail lines.");

            // 2. Import 1-step: Create & Submit (PENDING + status_history + AuditLog CREATE & SUBMIT)
            var impSubRes = await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-1STEP-SUB",
                SupplierId = 1,
                ImportDate = today,
                SubmitAfterCreate = true,
                Details = [new AddImportDetailRequest { ProductId = 1, Quantity = 5, UnitPrice = 11000m }]
            }, employee);
            Require(impSubRes == CreateOrderResult.CreatedAndSubmitted, $"1-step import submit failed: {impSubRes}");
            var impSub = await db.ImportOrders.Include(o => o.ImportOrderDetails).SingleAsync(o => o.Code == "PN-1STEP-SUB");
            Require(impSub.Status == OrderStatus.Pending && impSub.ImportOrderDetails.Count == 1,
                "1-step import submit did not transition to PENDING with details.");
            Require(await db.StatusHistories.AnyAsync(h => h.DocumentType == "IMPORT_ORDER" && h.DocumentId == impSub.Id && h.OldStatus == OrderStatus.Draft && h.NewStatus == OrderStatus.Pending),
                "1-step import submit did not write StatusHistory DRAFT -> PENDING.");
            Require(await db.AuditLogs.CountAsync(a => a.Module == "IMPORT" && a.ReferenceId == impSub.Id && (a.Action == "CREATE" || a.Action == "SUBMIT")) == 2,
                "1-step import submit did not write CREATE and SUBMIT AuditLogs.");

            // 3. Import 1-step Rollback: invalid detail (missing expiry, HSD <= NSX, inactive product, submit with 0 lines) -> NO empty draft header created!
            var importCountBefore = await db.ImportOrders.CountAsync();
            Require(await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-FAIL-EXP",
                SupplierId = 1,
                ImportDate = today,
                SubmitAfterCreate = true,
                Details = [new AddImportDetailRequest { ProductId = 2, Quantity = 1, UnitPrice = 15000m }] // HasExpiry=true without ExpiryDate
            }, employee) == CreateOrderResult.ExpiryRequired, "Missing expiry on HasExpiry product was not rejected.");

            Require(await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-FAIL-RANGE",
                SupplierId = 1,
                ImportDate = today,
                Details = [new AddImportDetailRequest { ProductId = 2, Quantity = 1, UnitPrice = 15000m, ManufacturingDate = new DateOnly(2026, 6, 10), ExpiryDate = new DateOnly(2026, 6, 10) }]
            }, employee) == CreateOrderResult.InvalidExpiryRange, "HSD <= NSX was not rejected.");

            Require(await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-FAIL-INACTIVE",
                SupplierId = 1,
                ImportDate = today,
                Details = [new AddImportDetailRequest { ProductId = 3, Quantity = 1, UnitPrice = 5000m }]
            }, employee) == CreateOrderResult.ProductUnavailable, "Inactive product was not rejected.");

            Require(await service.CreateImportAsync(new CreateImportOrderRequest
            {
                Code = "PN-FAIL-EMPTY",
                SupplierId = 1,
                ImportDate = today,
                SubmitAfterCreate = true,
                Details = []
            }, employee) == CreateOrderResult.DetailsRequiredForSubmit, "Submit with 0 details was not rejected.");

            Require(await db.ImportOrders.CountAsync() == importCountBefore,
                "Failed 1-step import creation left orphaned empty draft header in DB!");

            // 4. Export 1-step Delivery: auto-generated code + Save Draft & Create+Submit
            var expSubRes = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = "DELIVERY",
                Destination = "Đại lý Bình Thạnh",
                ExportDate = today,
                SubmitAfterCreate = true,
                AutoGenerateCode = true,
                Details = [new AddExportDetailRequest { ProductId = 1, Quantity = 4 }] // Employee uses default ExportPrice=20000
            }, employee);
            Require(expSubRes == CreateOrderResult.CreatedAndSubmitted, $"1-step export submit failed: {expSubRes}");
            var expSub = await db.ExportOrders.Include(o => o.ExportOrderDetails).SingleAsync(o => o.Destination == "Đại lý Bình Thạnh");
            Require(expSub.Code.StartsWith("PX-") && expSub.Status == OrderStatus.Pending &&
                    expSub.ExportOrderDetails.Single().UnitPrice == 20000m,
                "1-step export submit did not auto-generate PX code, default ExportPrice, or transition to PENDING.");
            Require(await db.StatusHistories.AnyAsync(h => h.DocumentType == "EXPORT_ORDER" && h.DocumentId == expSub.Id && h.OldStatus == OrderStatus.Draft && h.NewStatus == OrderStatus.Pending),
                "1-step export submit did not write StatusHistory.");

            // 5. Export 1-step Damaged: Create & Submit as MANAGER; blocked as EMPLOYEE
            var empDmgRes = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = "DAMAGE",
                Reason = "Hư hỏng",
                ExportDate = today,
                SubmitAfterCreate = true,
                Details = [new AddExportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = 20000m }]
            }, employee);
            Require(empDmgRes == CreateOrderResult.Forbidden, "EMPLOYEE was allowed to create DAMAGE order.");

            var mgrDmgRes = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = "EXPIRED",
                Reason = "Hết hạn lô 01",
                ExportDate = today,
                SubmitAfterCreate = true,
                Details = [new AddExportDetailRequest { ProductId = 2, Quantity = 2, UnitPrice = 25000m }]
            }, manager);
            Require(mgrDmgRes == CreateOrderResult.CreatedAndSubmitted, $"1-step damaged submit failed: {mgrDmgRes}");

            // 6. Export 1-step Rollback: combined quantity exceeds available stock (6 + 5 = 11 > 10) -> NO empty draft header created!
            var exportCountBefore = await db.ExportOrders.CountAsync();
            var overStockRes = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = "DELIVERY",
                Code = "PX-OVERSTOCK",
                Destination = "Kho B",
                ExportDate = today,
                SubmitAfterCreate = true,
                Details =
                [
                    new AddExportDetailRequest { ProductId = 1, Quantity = 6 },
                    new AddExportDetailRequest { ProductId = 1, Quantity = 5 }
                ]
            }, employee);
            Require(overStockRes == CreateOrderResult.InsufficientStock, $"Overstock 1-step export returned {overStockRes}.");

            var empPriceEditRes = await service.CreateExportAsync(new CreateExportOrderRequest
            {
                Type = "DELIVERY",
                Code = "PX-BADPRICE",
                Destination = "Kho B",
                ExportDate = today,
                Details = [new AddExportDetailRequest { ProductId = 1, Quantity = 1, UnitPrice = 1m }]
            }, employee);
            Require(empPriceEditRes == CreateOrderResult.PriceNotAllowed, $"Employee price override returned {empPriceEditRes}.");

            Require(await db.ExportOrders.CountAsync() == exportCountBefore,
                "Failed 1-step export creation left orphaned empty draft header in DB!");
        }

        // 7. Controller HTTP check: failed POST /ExportOrder/Create restores modal payload and does NOT persist an empty draft
        await using var host = await StartRealRepositoryHostAsync(dbName);
        using var client = host.CreateClient();
        var exportPageHtml = await GetStringAsAsync(client, "/ExportOrder/Index", 20, "EMPLOYEE");
        var token = ExtractToken(exportPageHtml);
        var failedPost = await PostAsAsync(client, "/ExportOrder/Create", 20, "EMPLOYEE", new()
        {
            ["__RequestVerificationToken"] = token,
            ["Type"] = "DELIVERY",
            ["AutoGenerateCode"] = "true",
            ["Destination"] = "Chi nhánh Cần Thơ",
            ["ExportDate"] = "2026-06-20",
            ["SubmitAfterCreate"] = "true",
            ["Details[0].ProductId"] = "1",
            ["Details[0].Quantity"] = "999"
        });
        Require(failedPost.StatusCode == HttpStatusCode.OK, $"Expected restored view (200), got {failedPost.StatusCode}");
        var restoredHtml = WebUtility.HtmlDecode(await failedPost.Content.ReadAsStringAsync());
        var restoreMatch = Regex.Match(
            restoredHtml,
            "<script[^>]*id=\"restoreCreateExport\"[^>]*>([\\s\\S]*?)</script>",
            RegexOptions.IgnoreCase);
        Require(restoreMatch.Success, "Failed 1-step POST /ExportOrder/Create did not render restoreCreateExport JSON script.");
        using var restoreDoc = JsonDocument.Parse(restoreMatch.Groups[1].Value);
        var root = restoreDoc.RootElement;
        var restoredErr = root.GetProperty("error").GetString() ?? string.Empty;
        var restoredOrder = root.GetProperty("order");
        Require(restoredOrder.GetProperty("destination").GetString() == "Chi nhánh Cần Thơ" &&
                restoredOrder.GetProperty("submitAfterCreate").GetBoolean() &&
                restoredOrder.GetProperty("details").GetArrayLength() == 1 &&
                restoredOrder.GetProperty("details")[0].GetProperty("productId").GetInt32() == 1 &&
                restoredOrder.GetProperty("details")[0].GetProperty("quantity").GetInt32() == 999 &&
                restoredErr.Contains("Không đủ tồn kho khả dụng"),
            $"Failed 1-step POST /ExportOrder/Create restore payload mismatch: {restoreMatch.Groups[1].Value}");
    }

    private static WarehouseDbContext CreateInMemoryOrderDb(string dbName) =>
        new(new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task<TestHost> StartRealRepositoryHostAsync(string dbName)
    {
        var root = Path.GetFullPath("WarehouseManagement");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ImportOrderController).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(ImportOrderController).Assembly);
        builder.Services.AddScoped(_ => CreateInMemoryOrderDb(dbName));
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication("MvcCookie")
            .AddScheme<AuthenticationSchemeOptions, ActionHeaderAuthHandler>("MvcCookie", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<ISupplierStore, SupplierRepository>();
        builder.Services.AddScoped<IProductStore, ProductRepository>();
        builder.Services.AddScoped<SupplierService>();
        builder.Services.AddScoped<ProductService>();
        builder.Services.AddScoped<OrderRepository>();
        builder.Services.AddScoped<IOrderStore>(sp => sp.GetRequiredService<OrderRepository>());
        builder.Services.AddScoped<OrderService>();

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new TestHost(app, address);
    }

    private static string ExtractRow(string html, string code)
    {
        var match = Regex.Match(
            html,
            "<tr\\s+class=\"order-row\"[^>]*data-code=\"" + Regex.Escape(code) + "\"[\\s\\S]*?</tr>",
            RegexOptions.IgnoreCase);
        Require(match.Success, $"Could not find rendered table row for order code '{code}'.");
        return match.Value;
    }

    private static string ExtractToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Require(match.Success, "Could not find antiforgery token in rendered HTML.");
        return match.Groups[1].Value;
    }

    private static FailedOrderActionState ExtractRestoreOrderAction(string html)
    {
        var match = Regex.Match(
            html,
            "<script[^>]*id=\"restoreOrderAction\"[^>]*>([\\s\\S]*?)</script>",
            RegexOptions.IgnoreCase);
        Require(match.Success, "Could not find restoreOrderAction JSON script in rendered HTML.");
        var state = JsonSerializer.Deserialize<FailedOrderActionState>(
            match.Groups[1].Value,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Require(state is not null, "Failed to deserialize restoreOrderAction JSON payload.");
        return state!;
    }

    private static async Task<string> GetStringAsAsync(HttpClient client, string path, int userId, string role)
    {
        var resp = await SendAsAsync(client, HttpMethod.Get, path, userId, role);
        Require(resp.StatusCode == HttpStatusCode.OK, $"GET {path} as {role} returned {(int)resp.StatusCode}.");
        return await resp.Content.ReadAsStringAsync();
    }

    private static async Task<HttpResponseMessage> PostAsAsync(
        HttpClient client, string path, int userId, string role, Dictionary<string, string> form)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Add("X-Test-UserId", userId.ToString());
        req.Headers.Add("X-Test-Role", role);
        return await client.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> SendAsAsync(
        HttpClient client, HttpMethod method, string path, int userId, string role)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add("X-Test-UserId", userId.ToString());
        req.Headers.Add("X-Test-Role", role);
        return await client.SendAsync(req);
    }

    private static async Task<TestHost> StartHostAsync(FakeActionOrderStore store,
        IDashboardStore? dashboard = null, IInventoryStore? inventory = null)
    {
        var root = Path.GetFullPath("WarehouseManagement");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ImportOrderController).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllersWithViews(options => options.Filters.Add<NotificationChangeFilter>())
            .AddApplicationPart(typeof(ImportOrderController).Assembly);
        var database = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<WarehouseDbContext>(options => options.UseInMemoryDatabase(database));
        builder.Services.AddScoped<IExpiryAlertStore, CheckExpiryStore>();
        builder.Services.AddScoped<ExpiryAlertService>();
        builder.Services.AddScoped<INotificationStore, NotificationRepository>();
        builder.Services.AddScoped<NotificationService>();
        builder.Services.AddScoped<IDashboardStore>(_ => dashboard ?? new CheckDashboardStore());
        builder.Services.AddScoped<DashboardService>();
        builder.Services.AddScoped<IInventoryStore>(_ => inventory ?? new CheckInventoryStore { Rows = InventoryChecks.SampleRows() });
        builder.Services.AddScoped<InventoryService>();
        builder.Services.AddSingleton<INotificationBroadcaster, NotificationBroadcaster>();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication("MvcCookie")
            .AddScheme<AuthenticationSchemeOptions, ActionHeaderAuthHandler>("MvcCookie", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IOrderStore>(store);
        builder.Services.AddSingleton<ISupplierStore, EmptySupplierStore>();
        builder.Services.AddSingleton<IProductStore, EmptyProductStore>();
        builder.Services.AddScoped<SupplierService>();
        builder.Services.AddScoped<ProductService>();
        builder.Services.AddScoped<OrderService>();

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new TestHost(app, address);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ChartDashboardStore : IDashboardStore
    {
        private readonly CheckDashboardStore defaults = new();
        public bool HasOrders { get; set; }

        public Task<List<VImportOrderTotal>> GetImportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive) =>
            Task.FromResult<List<VImportOrderTotal>>(HasOrders ?
            [
                new() { ImportDate = fromInclusive, Status = OrderStatus.Approved, TotalQuantity = 40 },
                new() { ImportDate = fromInclusive, Status = OrderStatus.Pending, TotalQuantity = 100 }
            ] : []);

        public Task<List<VExportOrderTotal>> GetExportOrdersInRangeAsync(DateOnly fromInclusive, DateOnly toExclusive, bool includeDamagedAndExpired)
        {
            var orders = new List<VExportOrderTotal>();
            if (HasOrders)
            {
                orders.Add(new() { ExportDate = fromInclusive, Type = "DELIVERY", Status = OrderStatus.Approved, TotalQuantity = 20 });
                if (includeDamagedAndExpired)
                    orders.Add(new() { ExportDate = fromInclusive, Type = "DAMAGE", Status = OrderStatus.Approved, TotalQuantity = 80 });
            }
            return Task.FromResult(orders);
        }

        public Task<List<VLowStockAlert>> GetLowStockAlertsAsync() => defaults.GetLowStockAlertsAsync();
        public Task<List<VImportOrderTotal>> GetRecentImportOrdersAsync(int take) => defaults.GetRecentImportOrdersAsync(take);
        public Task<List<VExportOrderTotal>> GetRecentExportOrdersAsync(int take, bool includeDamagedAndExpired) =>
            defaults.GetRecentExportOrdersAsync(take, includeDamagedAndExpired);
        public Task<DashboardPendingApprovalCounts> GetPendingApprovalCountsAsync() => defaults.GetPendingApprovalCountsAsync();
        public Task<DashboardPersonalTaskCounts> GetPersonalTaskCountsAsync(int userId) => defaults.GetPersonalTaskCountsAsync(userId);
        public Task<DashboardAdminSystemStats> GetAdminSystemStatsAsync(DateTime todayStartGmt7, DateTime tomorrowStartGmt7) =>
            defaults.GetAdminSystemStatsAsync(todayStartGmt7, tomorrowStartGmt7);
    }

    private sealed class TestHost(WebApplication app, string address) : IAsyncDisposable
    {
        public HttpClient CreateClient() =>
            new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true, CookieContainer = new CookieContainer() })
            {
                BaseAddress = new Uri(address)
            };

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class ActionHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-UserId", out var uid) ||
                !Request.Headers.TryGetValue("X-Test-Role", out var role))
                return Task.FromResult(AuthenticateResult.NoResult());

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, uid.ToString()),
                new Claim(ClaimTypes.Role, role.ToString()),
                new Claim(ClaimTypes.Name, role.ToString())
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeActionOrderStore : IOrderStore
    {
        public ApproveOrderResult NextImportApproveResult { get; set; } = ApproveOrderResult.Approved;
        public ApproveOrderResult NextExportApproveResult { get; set; } = ApproveOrderResult.Approved;
        public RejectOrderResult NextRejectResult { get; set; } = RejectOrderResult.Rejected;
        public CancelOrderResult NextCancelResult { get; set; } = CancelOrderResult.Cancelled;

        private readonly List<VImportOrderTotal> _imports =
        [
            new() { Id = 1, Code = "PN-DRAFT", SupplierId = 1, SupplierName = "NCC A", ImportDate = new DateOnly(2026, 6, 1), Status = "DRAFT", LineCount = 1, TotalQuantity = 10, TotalAmount = 100000m },
            new() { Id = 2, Code = "PN-PENDING", SupplierId = 1, SupplierName = "NCC A", ImportDate = new DateOnly(2026, 6, 2), Status = "PENDING", LineCount = 1, TotalQuantity = 20, TotalAmount = 200000m },
            new() { Id = 3, Code = "PN-APPROVED", SupplierId = 1, SupplierName = "NCC A", ImportDate = new DateOnly(2026, 6, 3), Status = "APPROVED", LineCount = 1, TotalQuantity = 30, TotalAmount = 300000m },
            new() { Id = 4, Code = "PN-REJECTED", SupplierId = 1, SupplierName = "NCC A", ImportDate = new DateOnly(2026, 6, 4), Status = "REJECTED", LineCount = 1, TotalQuantity = 40, TotalAmount = 400000m },
            new() { Id = 5, Code = "PN-CANCELLED", SupplierId = 1, SupplierName = "NCC A", ImportDate = new DateOnly(2026, 6, 5), Status = "CANCELLED", LineCount = 1, TotalQuantity = 50, TotalAmount = 500000m }
        ];

        private readonly List<VExportOrderTotal> _exports =
        [
            new() { Id = 11, Code = "PX-DRAFT", Type = "DELIVERY", Destination = "CN1", ExportDate = new DateOnly(2026, 6, 1), Status = "DRAFT", LineCount = 1, TotalQuantity = 5, TotalAmount = 50000m },
            new() { Id = 12, Code = "PX-PENDING", Type = "DELIVERY", Destination = "CN1", ExportDate = new DateOnly(2026, 6, 2), Status = "PENDING", LineCount = 1, TotalQuantity = 6, TotalAmount = 60000m },
            new() { Id = 13, Code = "PX-APPROVED", Type = "DELIVERY", Destination = "CN1", ExportDate = new DateOnly(2026, 6, 3), Status = "APPROVED", LineCount = 1, TotalQuantity = 7, TotalAmount = 70000m },
            new() { Id = 14, Code = "PX-REJECTED", Type = "DELIVERY", Destination = "CN1", ExportDate = new DateOnly(2026, 6, 4), Status = "REJECTED", LineCount = 1, TotalQuantity = 8, TotalAmount = 80000m },
            new() { Id = 15, Code = "PX-CANCELLED", Type = "DELIVERY", Destination = "CN1", ExportDate = new DateOnly(2026, 6, 5), Status = "CANCELLED", LineCount = 1, TotalQuantity = 9, TotalAmount = 90000m },
            new() { Id = 21, Code = "PH-DRAFT", Type = "DAMAGE", ExportDate = new DateOnly(2026, 6, 1), Status = "DRAFT", LineCount = 1, TotalQuantity = 2, TotalAmount = 20000m },
            new() { Id = 22, Code = "PH-PENDING", Type = "DAMAGE", ExportDate = new DateOnly(2026, 6, 2), Status = "PENDING", LineCount = 1, TotalQuantity = 3, TotalAmount = 30000m },
            new() { Id = 23, Code = "PH-APPROVED", Type = "EXPIRED", ExportDate = new DateOnly(2026, 6, 3), Status = "APPROVED", LineCount = 1, TotalQuantity = 4, TotalAmount = 40000m },
            new() { Id = 24, Code = "PH-REJECTED", Type = "DAMAGE", ExportDate = new DateOnly(2026, 6, 4), Status = "REJECTED", LineCount = 1, TotalQuantity = 5, TotalAmount = 50000m },
            new() { Id = 25, Code = "PH-CANCELLED", Type = "EXPIRED", ExportDate = new DateOnly(2026, 6, 5), Status = "CANCELLED", LineCount = 1, TotalQuantity = 6, TotalAmount = 60000m }
        ];

        public Task<OrderHistoryHeader?> GetOrderHistoryHeaderAsync(int id, bool isImport)
        {
            if (isImport)
            {
                var imp = _imports.FirstOrDefault(o => o.Id == id);
                return Task.FromResult(imp is null ? null : new OrderHistoryHeader(imp.Id, imp.Code, imp.Status, false, false));
            }
            var exp = _exports.FirstOrDefault(o => o.Id == id);
            if (exp is null) return Task.FromResult<OrderHistoryHeader?>(null);
            var isDamaged = exp.Type != "DELIVERY";
            return Task.FromResult<OrderHistoryHeader?>(new OrderHistoryHeader(exp.Id, exp.Code, exp.Status, isDamaged, isDamaged));
        }

        public Task<OrderDetailViewModel?> GetOrderDetailAsync(int id, bool isImport) =>
            Task.FromResult<OrderDetailViewModel?>(null);
        public Task<List<StatusHistory>> GetStatusHistoryAsync(int id, bool isImport) => Task.FromResult<List<StatusHistory>>([]);
        public Task<List<VImportOrderTotal>> GetImportTotalsAsync(ImportOrderFilterRequest? filter = null) => Task.FromResult(_imports.ToList());
        public Task<Dictionary<int, ImportOrderDraftInfo>> GetImportDraftInfosAsync(IReadOnlyCollection<int> orderIds) =>
            Task.FromResult(new Dictionary<int, ImportOrderDraftInfo>());
        public Task<bool> ProductExistsAsync(int productId) => Task.FromResult(false);
        public Task<List<ProductImportHistoryItem>> GetProductImportHistoryAsync(int productId, string? status = null) =>
            Task.FromResult<List<ProductImportHistoryItem>>([]);
        public Task<List<VExportOrderTotal>> GetExportTotalsAsync(bool damaged, ExportOrderFilterRequest? filter = null) =>
            Task.FromResult(_exports.Where(o => damaged ? o.Type != "DELIVERY" : o.Type == "DELIVERY").ToList());
        public Task<List<VExportOrderTotal>> GetExportTotalsAsync(ExportOrderFilterScope scope, ExportOrderFilterRequest? filter = null) =>
            Task.FromResult(scope switch
            {
                ExportOrderFilterScope.DeliveryOnly => _exports.Where(o => o.Type == "DELIVERY").ToList(),
                ExportOrderFilterScope.DamagedOnly => _exports.Where(o => o.Type != "DELIVERY").ToList(),
                _ => _exports.ToList()
            });
        public Task<Dictionary<int, ExportOrderDraftInfo>> GetExportDraftInfosAsync(IReadOnlyCollection<int> orderIds) =>
            Task.FromResult(new Dictionary<int, ExportOrderDraftInfo>());
        public Task<List<string>> GetDeliveryDestinationsAsync() => Task.FromResult<List<string>>(["CN1"]);
        public Task<bool> SupplierIsActiveAsync(int id) => Task.FromResult(true);
        public Task<string?> CreateEntryAsync(OrderEntryRequest request, int userId, bool isImport) => throw new NotImplementedException();
        public Task<bool> CreateImportAsync(ImportOrder order) => throw new NotImplementedException();
        public Task<CreateOrderResult> CreateImportWithDetailsAsync(ImportOrder order, List<AddImportDetailRequest> details, bool submitAfterCreate) => throw new NotImplementedException();
        public Task<bool> CreateExportAsync(ExportOrder order) => throw new NotImplementedException();
        public Task<CreateOrderResult> CreateExportWithDetailsAsync(ExportOrder order, List<AddExportDetailRequest> details, bool canManage, bool submitAfterCreate) => throw new NotImplementedException();
        public Task<CopyOrderResult> CopyAsync(int id, int userId, bool isImport, bool canManage) => throw new NotImplementedException();
        public Task<AddDetailsResult> AddImportDetailsAsync(int id, List<AddImportDetailRequest> lines) => throw new NotImplementedException();
        public Task<AddDetailsResult> AddExportDetailsAsync(int id, List<AddExportDetailRequest> lines, bool canManage) => throw new NotImplementedException();
        public Task<UpdateOrderResult> UpdateImportAsync(int id, UpdateImportOrderRequest request, int? userId = null) => throw new NotImplementedException();
        public Task<UpdateOrderResult> UpdateExportAsync(int id, UpdateExportOrderRequest request, bool canManage, int? userId = null) => throw new NotImplementedException();
        public Task<DeleteOrderResult> DeleteDraftAsync(int id, bool isImport, bool canManage, int? userId = null) => throw new NotImplementedException();
        public Task<SubmitOrderResult> SubmitAsync(int id, int userId, bool isImport) => throw new NotImplementedException();

        public Task<RejectOrderResult> RejectAsync(int id, int userId, bool isImport, string reason) =>
            Task.FromResult(NextRejectResult);

        public Task<ReopenOrderResult> ReopenAsync(int id, int userId, bool isImport, bool canManage)
        {
            if (isImport)
            {
                var imp = _imports.FirstOrDefault(o => o.Id == id);
                if (imp is null) return Task.FromResult(ReopenOrderResult.NotFound);
                return Task.FromResult(imp.Status == "REJECTED" ? ReopenOrderResult.Reopened : ReopenOrderResult.NotRejected);
            }
            var exp = _exports.FirstOrDefault(o => o.Id == id);
            if (exp is null) return Task.FromResult(ReopenOrderResult.NotFound);
            if (exp.Type != "DELIVERY" && !canManage) return Task.FromResult(ReopenOrderResult.Forbidden);
            return Task.FromResult(exp.Status == "REJECTED" ? ReopenOrderResult.Reopened : ReopenOrderResult.NotRejected);
        }

        public Task<CancelOrderResult> CancelAsync(int id, int userId, bool isImport, string reason) =>
            Task.FromResult(NextCancelResult);

        public Task<ApproveOrderResult> ApproveAsync(int id, int userId, bool isImport) =>
            Task.FromResult(isImport ? NextImportApproveResult : NextExportApproveResult);
    }

    private sealed class EmptySupplierStore : ISupplierStore
    {
        public Task<List<Supplier>> GetAllAsync() => Task.FromResult<List<Supplier>>([]);
        public Task<Supplier?> GetByIdAsync(int id) => Task.FromResult<Supplier?>(null);
        public Task<Supplier> CreateAsync(Supplier supplier) => throw new NotImplementedException();
        public Task SaveChangesAsync() => Task.CompletedTask;
    }

    private sealed class EmptyProductStore : IProductStore
    {
        public Task<List<Product>> GetAllAsync() => Task.FromResult<List<Product>>([]);
        public Task<List<Product>> GetActiveAsync() => Task.FromResult<List<Product>>([]);
        public Task<Product?> GetByIdAsync(int id) => Task.FromResult<Product?>(null);
        public Task<Product?> GetActiveByIdAsync(int id) => Task.FromResult<Product?>(null);
        public Task<Product?> GetForUpdateAsync(int id) => Task.FromResult<Product?>(null);
        public Task<bool> SkuOrBarcodeExistsAsync(string sku, string? barcode, int? exceptId = null) => Task.FromResult(false);
        public Task<bool> CategoryIsActiveAsync(int categoryId) => Task.FromResult(true);
        public Task<bool> UnitIsActiveAsync(int unitId) => Task.FromResult(true);
        public Task<bool> DeactivateAsync(int id) => Task.FromResult(false);
        public Task<bool> ActivateAsync(int id) => Task.FromResult(false);
        public Task<bool> TryCreateAsync(Product product) => Task.FromResult(false);
        public Task<bool> TrySaveChangesAsync() => Task.FromResult(false);
    }
}
