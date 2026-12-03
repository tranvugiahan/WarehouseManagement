using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class SupplierRepository(WarehouseDbContext db) : ISupplierStore
{
    public Task<List<Supplier>> GetAllAsync() =>
        db.Suppliers.AsNoTracking().OrderBy(supplier => supplier.Id).ToListAsync();

    public Task<Supplier?> GetByIdAsync(int id) =>
        db.Suppliers.SingleOrDefaultAsync(supplier => supplier.Id == id);

    public async Task<Supplier> CreateAsync(Supplier supplier)
    {
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier;
    }

    public async Task SaveChangesAsync() => await db.SaveChangesAsync();
}
