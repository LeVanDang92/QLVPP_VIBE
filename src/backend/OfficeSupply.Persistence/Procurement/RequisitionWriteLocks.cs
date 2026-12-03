using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal static class RequisitionWriteLocks
{
    internal static IQueryable<Requisition> ById(OfficeSupplyDbContext db, Guid id) =>
        db.Set<Requisition>().FromSql($"""
            SELECT * FROM [procurement].[Requisitions] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Requisitions)) WHERE [Id] = {id}
            """);
}
