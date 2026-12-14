using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public interface ISupplierStore
{
    Task<List<Supplier>> GetAllAsync();
    Task<Supplier?> GetByIdAsync(int id);
    Task<bool> NameExistsAsync(string name, int? exceptId = null);
    Task<Supplier> CreateAsync(Supplier supplier);
    Task SaveChangesAsync();
}

public enum SupplierWriteResult
{
    Success,
    NotFound,
    NameConflict
}

public sealed class SupplierService(ISupplierStore suppliers)
{
    public Task<List<Supplier>> GetAllAsync() => suppliers.GetAllAsync();

    public async Task<Supplier?> CreateAsync(CreateSupplierRequest request)
    {
        var name = request.Name;
        if (await suppliers.NameExistsAsync(name))
            return null;

        var supplier = new Supplier();
        ApplyRequest(supplier, request);
        return await suppliers.CreateAsync(supplier);
    }

    public async Task<SupplierWriteResult> UpdateAsync(int id, UpdateSupplierRequest request)
    {
        var supplier = await suppliers.GetByIdAsync(id);
        if (supplier is null)
            return SupplierWriteResult.NotFound;

        var name = request.Name;
        if (await suppliers.NameExistsAsync(name, id))
            return SupplierWriteResult.NameConflict;

        ApplyRequest(supplier, request);
        await suppliers.SaveChangesAsync();
        return SupplierWriteResult.Success;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        var supplier = await suppliers.GetByIdAsync(id);
        if (supplier is null)
            return false;

        if (supplier.Status != "INACTIVE")
        {
            supplier.Status = "INACTIVE";
            await suppliers.SaveChangesAsync();
        }
        return true;
    }

    private static void ApplyRequest(Supplier supplier, CreateSupplierRequest request)
    {
        supplier.Name = request.Name;
        supplier.Phone = request.Phone;
        supplier.Email = request.Email;
        supplier.Address = request.Address;
        supplier.Status = request.Status;
    }
}
