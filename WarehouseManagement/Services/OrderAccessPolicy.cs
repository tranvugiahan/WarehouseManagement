namespace WarehouseManagement.Services;

internal static class OrderAccessPolicy
{
    public static bool CanModify(int createdBy, int userId, bool canManage, bool isDamaged = false) =>
        userId > 0 && (canManage || (!isDamaged && createdBy == userId));

    public static bool CanSubmit(int createdBy, int userId, bool canManage, bool isDamaged = false) =>
        createdBy == userId && CanModify(createdBy, userId, canManage, isDamaged);
}
