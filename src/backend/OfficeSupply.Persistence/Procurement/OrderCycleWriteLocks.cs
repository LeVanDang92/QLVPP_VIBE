using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal static class OrderCycleWriteLocks
{
    // Order-cycle writers and future submissions must lock this same indexed row before reading eligibility.
    internal static IQueryable<OrderCycle> ById(OfficeSupplyDbContext db, Guid id) =>
        db.OrderCycles.FromSql($"""
            SELECT * FROM [procurement].[OrderCycles] WITH (UPDLOCK, ROWLOCK, INDEX(PK_OrderCycles))
            WHERE [Id] = {id}
            """);
}
