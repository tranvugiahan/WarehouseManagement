using System.Security.Claims;
using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public enum AuditLogQueryResult
{
    Found,
    Forbidden
}

public sealed record AuditLogQueryPage(
    IReadOnlyList<AuditLog> Items,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record AuditLogExportBatch(
    IReadOnlyList<AuditLog> Items,
    int TotalMatchingCount,
    int MaxRows)
{
    public bool IsTruncated => TotalMatchingCount > Items.Count;
}

public sealed record AuditLogReferenceInfo(string Summary, string? Url);

public interface IAuditLogStore
{
    Task<AuditLogQueryPage> QueryAsync(AuditLogFilterRequest filter);
    Task<AuditLogExportBatch> QueryAllForExportAsync(AuditLogFilterRequest filter, int maxRows = AuditLogService.DefaultExportMaxRows);
    Task<IReadOnlyList<AuditLogUserOption>> GetFilterUsersAsync();
    Task<IReadOnlyList<string>> GetDistinctModulesAsync();
    Task<IReadOnlyDictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo>> ResolveReferencesAsync(
        IReadOnlyList<AuditLog> logs);
}

public sealed class AuditLogService(IAuditLogStore store)
{
    public const int DefaultExportMaxRows = 5000;
    public static bool IsAuthorizedAdmin(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true &&
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) &&
        userId > 0 &&
        user.IsInRole("ADMIN");

    public async Task<(AuditLogQueryResult Result, AuditLogPageViewModel? Model)> GetPageAsync(
        ClaimsPrincipal user,
        AuditLogFilterRequest? filter = null,
        bool hasInvalidFilterInput = false)
    {
        if (!IsAuthorizedAdmin(user))
            return (AuditLogQueryResult.Forbidden, null);

        var users = await store.GetFilterUsersAsync();
        var rawModules = await store.GetDistinctModulesAsync();
        var modules = AuditLogPolicy.BuildModuleOptions(rawModules);
        var todayGmt7 = AuditLogPolicy.TodayGmt7();

        if (hasInvalidFilterInput)
        {
            var (normalizedInvalid, _) = AuditLogPolicy.NormalizeFilter(filter);
            return (AuditLogQueryResult.Found, new AuditLogPageViewModel
            {
                Filter = normalizedInvalid,
                FilterError = AuditLogPolicy.InvalidFilterMessage,
                Items = [],
                Users = users,
                Modules = modules,
                TotalCount = 0,
                Page = 1,
                PageSize = normalizedInvalid.PageSize,
                TodayGmt7 = todayGmt7
            });
        }

        var (normalized, error) = AuditLogPolicy.NormalizeFilter(filter);
        if (error is not null)
        {
            return (AuditLogQueryResult.Found, new AuditLogPageViewModel
            {
                Filter = normalized,
                FilterError = error,
                Items = [],
                Users = users,
                Modules = modules,
                TotalCount = 0,
                Page = 1,
                PageSize = normalized.PageSize,
                TodayGmt7 = todayGmt7
            });
        }

        var pageResult = await store.QueryAsync(normalized);
        var references = await store.ResolveReferencesAsync(pageResult.Items);
        var userById = users.ToDictionary(u => u.Id);

        var items = pageResult.Items.Select(log => MapEntry(log, userById, references)).ToList();
        normalized.Page = pageResult.Page;
        normalized.PageSize = pageResult.PageSize;

        return (AuditLogQueryResult.Found, new AuditLogPageViewModel
        {
            Filter = normalized,
            FilterError = null,
            Items = items,
            Users = users,
            Modules = modules,
            TotalCount = pageResult.TotalCount,
            Page = pageResult.Page,
            PageSize = pageResult.PageSize,
            TodayGmt7 = todayGmt7
        });
    }

    public async Task<(AuditLogQueryResult Result, IReadOnlyList<AuditLogEntryViewModel> Items, AuditLogFilterRequest Filter, IReadOnlyList<AuditLogUserOption> Users, string? Error, int TotalMatchingCount, int AppliedMaxRows)>
        GetExportEntriesAsync(
            ClaimsPrincipal user,
            AuditLogFilterRequest? filter = null,
            bool hasInvalidFilterInput = false,
            int maxRows = DefaultExportMaxRows)
    {
        if (!IsAuthorizedAdmin(user))
            return (AuditLogQueryResult.Forbidden, [], new AuditLogFilterRequest(), [], null, 0, maxRows);

        var (normalized, error) = AuditLogPolicy.NormalizeFilter(filter);
        if (hasInvalidFilterInput)
            return (AuditLogQueryResult.Found, [], normalized, [], AuditLogPolicy.InvalidFilterMessage, 0, maxRows);

        if (error is not null)
            return (AuditLogQueryResult.Found, [], normalized, [], error, 0, maxRows);

        var users = await store.GetFilterUsersAsync();
        var batch = await store.QueryAllForExportAsync(normalized, maxRows);
        var references = await store.ResolveReferencesAsync(batch.Items);
        var userById = users.ToDictionary(u => u.Id);
        var items = batch.Items.Select(log => MapEntry(log, userById, references)).ToList();

        return (AuditLogQueryResult.Found, items, normalized, users, null, batch.TotalMatchingCount, batch.MaxRows);
    }

    private static AuditLogEntryViewModel MapEntry(
        AuditLog log,
        IReadOnlyDictionary<int, AuditLogUserOption> userById,
        IReadOnlyDictionary<(string CanonicalModule, long ReferenceId), AuditLogReferenceInfo> references)
    {
        var (canonicalModule, moduleLabel, moduleBadge) = AuditLogPolicy.GetModuleDisplay(log.Module);
        var (actionLabel, actionBadge) = AuditLogPolicy.GetActionDisplay(log.Action, canonicalModule);

        string fullName;
        string username;
        string role;
        string status;
        if (log.User is not null)
        {
            fullName = log.User.FullName;
            username = log.User.Username;
            role = log.User.Role;
            status = log.User.Status;
        }
        else if (userById.TryGetValue(log.UserId, out var option))
        {
            fullName = option.FullName;
            username = option.Username;
            role = option.Role;
            status = option.Status;
        }
        else
        {
            fullName = $"Người dùng #{log.UserId}";
            username = $"user-{log.UserId}";
            role = string.Empty;
            status = string.Empty;
        }

        string? referenceSummary = null;
        string? referenceUrl = null;
        if (log.ReferenceId.HasValue)
        {
            if (references.TryGetValue((canonicalModule, log.ReferenceId.Value), out var info))
            {
                referenceSummary = info.Summary;
                referenceUrl = info.Url;
            }
            else
            {
                referenceSummary = canonicalModule switch
                {
                    "IMPORT" => $"Phiếu nhập #{log.ReferenceId.Value}",
                    "EXPORT" => $"Phiếu xuất #{log.ReferenceId.Value}",
                    "STOCKTAKE" => $"Phiếu kiểm kê #{log.ReferenceId.Value}",
                    "USER" => $"Tài khoản #{log.ReferenceId.Value}",
                    _ => $"Bản ghi #{log.ReferenceId.Value}"
                };
            }
        }

        return new AuditLogEntryViewModel
        {
            Id = log.Id,
            UserId = log.UserId,
            UserFullName = fullName,
            Username = username,
            UserRole = role,
            UserStatus = status,
            Action = log.Action,
            ActionLabel = actionLabel,
            ActionBadgeClass = actionBadge,
            RawModule = log.Module,
            CanonicalModule = canonicalModule,
            ModuleLabel = moduleLabel,
            ModuleBadgeClass = moduleBadge,
            ReferenceId = log.ReferenceId,
            ReferenceSummary = referenceSummary,
            ReferenceUrl = referenceUrl,
            RawMetadata = log.Metadata,
            MetadataDetails = AuditLogPolicy.ParseMetadata(log.Metadata),
            CreatedAt = log.CreatedAt
        };
    }
}
