using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public interface IUnitStore
{
    Task<List<Unit>> GetAllAsync();
    Task<Unit?> GetByIdAsync(int id);
    Task<bool> NameExistsAsync(string name, int? exceptId = null);
    Task<bool> TryCreateAsync(Unit unit);
    Task<bool> TrySaveChangesAsync();
    Task SaveChangesAsync();
}

public enum UnitWriteResult
{
    Success,
    NotFound,
    NameConflict
}

public sealed class UnitService(IUnitStore units)
{
    public Task<List<Unit>> GetAllAsync() => units.GetAllAsync();

    public async Task<bool> CreateAsync(CreateUnitRequest request)
    {
        var name = request.Name.Trim();
        if (await units.NameExistsAsync(name))
            return false;

        return await units.TryCreateAsync(new Unit { Name = name, Status = request.Status });
    }

    public async Task<UnitWriteResult> UpdateAsync(int id, UpdateUnitRequest request)
    {
        var unit = await units.GetByIdAsync(id);
        if (unit is null)
            return UnitWriteResult.NotFound;

        var name = request.Name.Trim();
        if (await units.NameExistsAsync(name, id))
            return UnitWriteResult.NameConflict;

        unit.Name = name;
        unit.Status = request.Status;
        return await units.TrySaveChangesAsync()
            ? UnitWriteResult.Success
            : UnitWriteResult.NameConflict;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        var unit = await units.GetByIdAsync(id);
        if (unit is null)
            return false;

        if (unit.Status != "INACTIVE")
        {
            unit.Status = "INACTIVE";
            await units.SaveChangesAsync();
        }
        return true;
    }
}
