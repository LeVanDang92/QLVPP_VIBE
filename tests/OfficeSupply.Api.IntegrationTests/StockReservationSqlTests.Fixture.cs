using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Inventory;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    private static readonly DateTimeOffset Now = new(2035, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static StockReservationStore Reserve(OfficeSupplyDbContext db) =>
        new(db, new PermissionReader(db), new IdempotencyStore(db), TimeProvider.System);

    private static RequisitionStore Requests(OfficeSupplyDbContext db) =>
        new(db, new PermissionReader(db), new SqlDocumentNumberGenerator(db, TimeProvider.System),
            new IdempotencyStore(db), TimeProvider.System, new SqlOutboxWriter(db, TimeProvider.System));

    private static string Connection()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_STOCK_RESERVATION_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires the isolated S4.5 catalog.");
        var target = new SqlConnectionStringBuilder(connection);
        Assert.Matches(@"^\(localdb\)\\QLVPP_S45_[a-f0-9]{8}$", target.DataSource);
        Assert.Matches("^QLVPP_S45_[a-f0-9]{10}_(Clean|Upgrade)$", target.InitialCatalog);
        return target.ConnectionString;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _prefix = $"S45-{Guid.NewGuid():N}"[..20];
        private readonly string _connection = Connection();
        private Guid _category;
        private Guid _cycle;
        private readonly Guid[] _departments = new Guid[3];
        private readonly Guid[] _products = new Guid[3];

        internal WebApplicationFactory<Program> Factory { get; }
        internal string Password { get; } = Guid.NewGuid().ToString("N");
        internal ApplicationUser Buyer { get; private set; } = new();
        internal ApplicationUser Owner { get; private set; } = new();
        internal ApplicationUser Admin { get; private set; } = new();
        internal Guid Warehouse { get; private set; }
        internal Guid DepartmentWarehouse { get; private set; }
        internal Guid InactiveCentral { get; private set; }
        internal Guid Unit { get; private set; }
        internal Guid OtherUnit { get; private set; }
        internal Requisition[] Requisitions { get; } = new Requisition[3];
        internal RequisitionItem First => Requisitions[0].Items.First();
        internal RequisitionItem MissingStock => Requisitions[0].Items.Last();
        internal RequisitionItem Competing => Assert.Single(Requisitions[1].Items);
        internal RequisitionItem Independent => Assert.Single(Requisitions[2].Items);

        private Fixture()
        {
            Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development").ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = _connection,
                        ["EmailConfiguration:EnableDelivery"] = "false"
                    }));
            });
        }

        internal OfficeSupplyDbContext Db(params IInterceptor[] interceptors) => new(
            new DbContextOptionsBuilder<OfficeSupplyDbContext>().UseSqlServer(_connection, sql => sql.UseCompatibilityLevel(130))
                .AddInterceptors(interceptors).Options);

        internal CreateStockReservation Command(RequisitionItem line, decimal quantity, Guid? key = null) =>
            new(Buyer.Id, _prefix, key ?? Guid.NewGuid(), line.Id, Warehouse, quantity);

        internal async Task<RequisitionOwnerAction> CancelAsync(int requisition = 0)
        {
            await using var db = Db();
            var row = await db.Set<Requisition>().SingleAsync(row => row.Id == Requisitions[requisition].Id, Token);
            return new(Owner.Id, _prefix, row.Id, Guid.NewGuid(), Convert.FromBase64String(RowVersions.Encode(db, row)),
                "Test cancellation", RequisitionOwnerOperation.Cancel);
        }

        internal static async Task<Fixture> CreateAsync(decimal onHand = 10m, decimal demand = 10m)
        {
            var fixture = new Fixture();
            try
            {
                await fixture.SeedAsync(onHand, demand);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        private async Task SeedAsync(decimal onHand, decimal demand)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var fixtureActor = Guid.NewGuid();
            var departments = Enumerable.Range(0, 3).Select(n => new Department($"{_prefix}-{n}", "Reservation QA", Now, null)).ToArray();
            for (var n = 0; n < departments.Length; n++) _departments[n] = departments[n].Id;

            var employee = new Employee(_prefix, "Reservation requester", _prefix + "@example.test", departments[0], Now, null);
            var category = new Category(_prefix, "Reservation QA", Now, fixtureActor);
            var unit = new UnitOfMeasure(_prefix, "Reservation unit", Now, fixtureActor);
            var otherUnit = new UnitOfMeasure(_prefix + "-ALT", "Alternate unit", Now, fixtureActor);
            _category = category.Id;
            Unit = unit.Id;
            OtherUnit = otherUnit.Id;
            var products = Enumerable.Range(0, 3).Select(n => new Product(
                new($"{_prefix}-{n}", "Reservation QA product", category.Id, unit.Id, null, 0m), Now, fixtureActor)).ToArray();
            for (var n = 0; n < products.Length; n++) _products[n] = products[n].Id;
            db.AddRange(departments);
            db.AddRange(employee, category, unit, otherUnit);
            db.AddRange(products);
            await db.SaveChangesAsync(Token);

            Owner = await CreateUserAsync("owner", "DepartmentStaff", employee.Id);
            Buyer = await CreateUserAsync("buyer", "PurchasingStaff");
            Admin = await CreateUserAsync("admin", "SystemAdmin");
            Warehouse = await db.Warehouses.Where(row => row.DepartmentId == null && row.IsActive)
                .Select(row => row.Id).SingleAsync(Token);
            var local = new Warehouse(_prefix, "Department warehouse", departments[0].Id, Now, Admin.Id);
            var inactive = new Warehouse(_prefix + "-OFF", "Inactive central warehouse", null, Now, Admin.Id);
            inactive.Deactivate(Now, Admin.Id);
            DepartmentWarehouse = local.Id;
            InactiveCentral = inactive.Id;
            var cycleCode = new DateOnly(4000, 1, 1).AddMonths(Random.Shared.Next(12000)).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var cycle = new OrderCycle(cycleCode, Now.AddDays(1), Now, Buyer.Id);
            cycle.Open(Now, Buyer.Id);
            cycle.Close(Now.AddDays(2), Buyer.Id);
            _cycle = cycle.Id;
            db.AddRange(cycle, local, inactive);

            for (var n = 0; n < Requisitions.Length; n++)
            {
                RequisitionLine Line(int product) => new(products[product].Id, unit.Id, demand, null);
                var req = new Requisition($"{_prefix}-{n}", cycle.Id, departments[n].Id, Owner.Id, null,
                    n switch { 0 => [Line(0), Line(2)], 1 => [Line(0)], _ => [Line(1)] }, Now);
                req.Submit(Owner.Id, Admin.Id, Now);
                req.Approve(Admin.Id, null, Now);
                Requisitions[n] = req;
                db.Add(req);
            }
            await db.SaveChangesAsync(Token);

            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await scope.ServiceProvider.GetRequiredService<IInventoryTransaction>().StageAsync(products.Take(2).Select(product =>
                new StockMovement(Warehouse, product.Id, StockMovementType.Receipt, onHand, Now,
                    StockMovementSourceType.GoodsReceipt, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single, null, Now, Buyer.Id)).ToArray(), Token);
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);

            async Task<ApplicationUser> CreateUserAsync(string suffix, string role, Guid? employeeId = null)
            {
                var user = new ApplicationUser
                {
                    UserName = $"{_prefix}-{suffix}",
                    Email = $"{_prefix}-{suffix}@example.test",
                    EmployeeId = employeeId,
                    MustChangePassword = false,
                    CreatedAt = Now
                };
                Assert.True((await users.CreateAsync(user, Password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
                return user;
            }
        }

        internal async Task CheckAsync(RequisitionItem line, decimal onHand, decimal reserved, int reservationCount)
        {
            await using var db = Db();
            var balance = await db.Set<StockBalance>().SingleAsync(row => row.WarehouseId == Warehouse && row.ProductId == line.ProductId, Token);
            var rows = await (from item in db.Set<RequisitionItem>()
                              join reservation in db.Set<StockReservation>() on item.Id equals reservation.RequisitionItemId
                              where item.ProductId == line.ProductId && reservation.WarehouseId == Warehouse
                              select reservation).ToArrayAsync(Token);
            Assert.Equal(reservationCount, rows.Length);
            Assert.Equal(reserved, rows.Sum(row => row.ActiveHeld));
            Assert.Equal((onHand, reserved), (balance.OnHand, balance.Reserved));
            Assert.Equal(1, await db.Set<StockMovement>().CountAsync(row => row.ProductId == line.ProductId, Token));
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var db = Db();
                await db.Database.ExecuteSqlAsync($"""
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;
                    DELETE r FROM [inventory].[StockReservations] r JOIN [procurement].[RequisitionItems] i ON r.RequisitionItemId=i.Id
                        JOIN [procurement].[Requisitions] q ON i.RequisitionId=q.Id WHERE q.CycleId={_cycle};
                    DELETE FROM [inventory].[StockMovements] WHERE ProductId IN ({_products[0]},{_products[1]},{_products[2]});
                    DELETE FROM [inventory].[StockBalances] WHERE ProductId IN ({_products[0]},{_products[1]},{_products[2]});
                    DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE FROM [system].[IdempotencyRecords] WHERE UserId IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE FROM [notification].[OutboxMessages] WHERE CreatedBy IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE a FROM [procurement].[ApprovalActions] a JOIN [procurement].[Requisitions] q ON q.Id=a.RequisitionId WHERE q.CycleId={_cycle};
                    DELETE i FROM [procurement].[RequisitionItems] i JOIN [procurement].[Requisitions] q ON q.Id=i.RequisitionId WHERE q.CycleId={_cycle};
                    DELETE FROM [procurement].[Requisitions] WHERE CycleId={_cycle};
                    DELETE FROM [procurement].[OrderCycles] WHERE Id={_cycle};
                    DELETE FROM [identity].[UserSessions] WHERE UserId IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE FROM [identity].[UserWarehouseAssignments] WHERE UserId IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE FROM [identity].[Users] WHERE Id IN ({Buyer.Id},{Owner.Id},{Admin.Id});
                    DELETE FROM [organization].[Employees] WHERE Code={_prefix};
                    DELETE FROM [inventory].[Warehouses] WHERE Id IN ({DepartmentWarehouse},{InactiveCentral});
                    DELETE FROM [organization].[Departments] WHERE Id IN ({_departments[0]},{_departments[1]},{_departments[2]});
                    DELETE FROM [catalog].[Products] WHERE Id IN ({_products[0]},{_products[1]},{_products[2]});
                    DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id IN ({Unit},{OtherUnit});
                    DELETE FROM [catalog].[Categories] WHERE Id={_category};
                    COMMIT;
                    """, CancellationToken.None);
            }
            finally
            {
                await Factory.DisposeAsync();
            }
        }
    }
}
