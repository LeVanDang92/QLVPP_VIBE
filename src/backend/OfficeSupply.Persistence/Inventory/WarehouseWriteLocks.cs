using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal static class WarehouseWriteLocks
{
    // Assignment validation and warehouse mutations must lock the same primary-key row.
    internal static IQueryable<Warehouse> Rows(OfficeSupplyDbContext db) =>
        db.Warehouses.FromSqlRaw("SELECT * FROM [inventory].[Warehouses] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Warehouses))");
}
