using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Models;

public sealed record AuditLogUserOption(int Id, string FullName, string Username, string Role, string Status);

public sealed record AuditLogModuleOption(string Key, string Label);

public sealed record AuditLogMetadataDetail(string Label, string Value);

public sealed class AuditLogEntryViewModel
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string UserFullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string UserStatus { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string ActionLabel { get; set; } = string.Empty;
    public string ActionBadgeClass { get; set; } = "audit-action-neutral";
    public string RawModule { get; set; } = string.Empty;
    public string CanonicalModule { get; set; } = string.Empty;
    public string ModuleLabel { get; set; } = string.Empty;
    public string ModuleBadgeClass { get; set; } = "audit-module-other";
    public long? ReferenceId { get; set; }
    public string? ReferenceSummary { get; set; }
    public string? ReferenceUrl { get; set; }
    public string? RawMetadata { get; set; }
    public IReadOnlyList<AuditLogMetadataDetail> MetadataDetails { get; set; } = [];
    public DateTime CreatedAt { get; set; }
}

public sealed class AuditLogPageViewModel
{
    public AuditLogFilterRequest Filter { get; set; } = new();
    public string? FilterError { get; set; }
    public IReadOnlyList<AuditLogEntryViewModel> Items { get; set; } = [];
    public IReadOnlyList<AuditLogUserOption> Users { get; set; } = [];
    public IReadOnlyList<AuditLogModuleOption> Modules { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public DateOnly TodayGmt7 { get; set; }
    public bool HasActiveFilters =>
        Filter.UserId.HasValue ||
        Filter.FromDate.HasValue ||
        Filter.ToDate.HasValue ||
        !string.IsNullOrEmpty(Filter.Module) ||
        !string.IsNullOrEmpty(Filter.Keyword);
}
