using WarehouseManagement.Models;
using WarehouseManagement.Models.Requests;

namespace WarehouseManagement.Services;

public interface ISupplierStore
{
    Task<List<Supplier>> GetAllAsync();
    Task<Supplier?> GetByIdAsync(int id);
    Task<Supplier> CreateAsync(Supplier supplier);
    Task SaveChangesAsync();
}

public sealed class SupplierService(ISupplierStore suppliers)
{
    public Task<List<Supplier>> GetAllAsync() => suppliers.GetAllAsync();

    public async Task<Supplier> CreateAsync(CreateSupplierRequest request)
    {
        var supplier = new Supplier();
        ApplyRequest(supplier, request);
        return await suppliers.CreateAsync(supplier);
    }

    public async Task<bool> UpdateAsync(int id, UpdateSupplierRequest request)
    {
        var supplier = await suppliers.GetByIdAsync(id);
        if (supplier is null)
            return false;

        ApplyRequest(supplier, request);
        await suppliers.SaveChangesAsync();
        return true;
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
        supplier.Name = request.Name.Trim();
        supplier.Phone = CleanOptional(request.Phone);
        supplier.Email = CleanOptional(request.Email);
        supplier.Address = CleanOptional(request.Address);
        supplier.Status = request.Status;
    }

    private static string? CleanOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
