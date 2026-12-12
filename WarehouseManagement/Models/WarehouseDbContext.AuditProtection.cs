using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Services;

namespace WarehouseManagement.Models;

// Keep custom append-only enforcement and GMT+7 defaults outside scaffold-generated files.
public partial class WarehouseDbContext
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceAuditLogRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceAuditLogRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnforceAuditLogRules()
    {
        foreach (var entry in ChangeTracker.Entries<AuditLog>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("BR-17: Không được sửa hoặc xóa bản ghi AuditLog.");

            if (entry.State == EntityState.Added && entry.Entity.CreatedAt == default)
                entry.Entity.CreatedAt = AuditLogPolicy.NowGmt7();
        }

        foreach (var entry in ChangeTracker.Entries<StatusHistory>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("BR-17: Không được sửa hoặc xóa bản ghi StatusHistory.");

            if (entry.State == EntityState.Added && entry.Entity.ChangedAt == default)
                entry.Entity.ChangedAt = AuditLogPolicy.NowGmt7();
        }

        foreach (var entry in ChangeTracker.Entries<StockMovement>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("BR-17: Không được sửa hoặc xóa bản ghi StockMovement.");

            if (entry.State == EntityState.Added && entry.Entity.CreatedAt == default)
                entry.Entity.CreatedAt = AuditLogPolicy.NowGmt7();
        }
    }
}
