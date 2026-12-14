using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class UnitRepository(WarehouseDbContext db) : IUnitStore
{
    public Task<List<Unit>> GetAllAsync() =>
        db.Units.AsNoTracking().OrderBy(unit => unit.Status != "ACTIVE").ThenByDescending(unit => unit.Id).ToListAsync();

    public Task<Unit?> GetByIdAsync(int id) =>
        db.Units.SingleOrDefaultAsync(unit => unit.Id == id);

    public Task<bool> NameExistsAsync(string name, int? exceptId = null) =>
        db.Units.AnyAsync(unit => unit.Name == name && (exceptId == null || unit.Id != exceptId));

    public async Task<bool> TryCreateAsync(Unit unit)
    {
        db.Units.Add(unit);
        return await TrySaveChangesAsync();
    }

    public async Task<bool> TrySaveChangesAsync()
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return false;
        }
    }

    public async Task SaveChangesAsync() => await db.SaveChangesAsync();
}
