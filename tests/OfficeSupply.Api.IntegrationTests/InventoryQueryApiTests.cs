using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class InventoryQueryApiTests
{
    private const string Balances = "/api/v1/stock-balances";
    private const string Movements = "/api/v1/stock-movements";
    private static readonly DateTimeOffset Start = new(2035, 11, 30, 17, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadInventory_RealSqlEnforcesScopesPagingDatesAndReadOnlyState()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_INVENTORY_QUERY_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires the isolated S4.4 database.");
        var target = new SqlConnectionStringBuilder(connection);
        Assert.StartsWith(@"(localdb)\QLVPP_S44_", target.DataSource, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("QLVPP_S44_", target.InitialCatalog, StringComparison.Ordinal);
        var trace = new QueryTrace();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connection,
                    ["EmailConfiguration:EnableDelivery"] = "false"
                }));
            builder.ConfigureServices(services => services.AddDbContext<OfficeSupplyDbContext>(options => options.AddInterceptors(trace)));
        });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal(target.InitialCatalog, db.Database.GetDbConnection().Database);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var prefix = $"S44-{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        var department = new Department(prefix + "-A", "Inventory QA A", Start, null);
        var other = new Department(prefix + "-B", "Inventory QA B", Start, null);
        var employee = new Employee(prefix, "Inventory QA", prefix + "@example.test", department, Start, null);
        var worker = MakeUser("assigned");
        var departmentUser = MakeUser("department", employee.Id);
        var company = MakeUser("company");
        var admin = MakeUser("admin");
        var warehouse = new Warehouse(prefix + "-A", "Assigned active warehouse", department.Id, Start, admin.Id);
        var hidden = new Warehouse(prefix + "-B", "Restricted warehouse", other.Id, Start, admin.Id);
        var inactive = new Warehouse(prefix + "-I", "Historical warehouse", department.Id, Start, admin.Id);
        inactive.Deactivate(Start, admin.Id);
        var category = new Category(prefix, "Inventory QA", Start, admin.Id);
        var unit = new UnitOfMeasure(prefix, "Cái", Start, admin.Id);
        var product = NewProduct("P");
        var oldProduct = NewProduct("H");
        var zero = NewProduct("Z");
        oldProduct.Deactivate(Start, admin.Id);
        var known = new[] { worker.Id, departmentUser.Id, company.Id, admin.Id };
        var fixtureWarehouses = new[] { warehouse.Id, hidden.Id, inactive.Id };
        var productIds = new[] { product.Id, oldProduct.Id, zero.Id };
        var incoming = Move(warehouse, product, 7m, Start.AddTicks(-1));
        var issue = Move(warehouse, product, -1.250m, Start);
        var tied = Move(warehouse, product, 0.001m, Start);
        var after = Move(warehouse, product, 1m, Start.AddDays(1));
        var concealed = Move(hidden, product, 999999999999999.999m, Start);
        var historical = Move(inactive, oldProduct, 2m, Start);
        var reversal = new StockMovement(warehouse.Id, product.Id, StockMovementType.Reversal, 0.125m, Start.AddTicks(1),
            concealed.SourceType, concealed.SourceId, concealed.SourceItemId, StockMovementLeg.ReverseSingle,
            concealed.Id, Start, admin.Id);
        using var assigned = Client();
        using var byDepartment = Client();
        using var all = Client();
        using var adminClient = Client();
        using var anonymous = Client();

        try
        {
            db.AddRange(department, other, employee, warehouse, hidden, inactive, category, unit, product, oldProduct, zero);
            await db.SaveChangesAsync(Token);
            foreach (var (user, roles) in new[]
            {
                (worker, new[] { "WarehouseStaff", "SystemAdmin" }),
                (departmentUser, new[] { "DepartmentStaff" }),
                (company, new[] { "Management" }),
                (admin, new[] { "SystemAdmin" })
            })
            {
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
                Assert.True((await users.AddToRolesAsync(user, roles)).Succeeded);
            }
            db.AddRange(new UserWarehouseAssignment(worker.Id, warehouse.Id), new UserWarehouseAssignment(worker.Id, inactive.Id),
                new UserWarehouseAssignment(admin.Id, warehouse.Id));
            await db.SaveChangesAsync(Token);
            await using (var transaction = await db.Database.BeginTransactionAsync(Token))
            {
                var engine = scope.ServiceProvider.GetRequiredService<IInventoryTransaction>();
                await engine.StageAsync([incoming, issue, tied, after, concealed, historical, reversal], Token);
                db.Add(StockBalance.CreateZero(warehouse.Id, zero.Id, Start, admin.Id));
                await db.SaveChangesAsync(Token);
                await transaction.CommitAsync(Token);
            }
            await db.Database.ExecuteSqlAsync($"""
                UPDATE [inventory].[StockBalances] SET [Reserved] = 1.125
                WHERE [WarehouseId] = {warehouse.Id} AND [ProductId] = {product.Id}
                """, Token);
            foreach (var (client, user) in new[] { (assigned, worker), (byDepartment, departmentUser), (all, company), (adminClient, admin) })
                await LoginAsync(client, Assert.IsType<string>(user.UserName), password);
            var before = await SnapshotAsync();

            await ExpectAsync(anonymous, Balances, HttpStatusCode.Unauthorized);
            await ExpectAsync(adminClient, $"{Balances}/options?kind=warehouse", HttpStatusCode.Forbidden);
            await ExpectAsync(adminClient, Movements, HttpStatusCode.Forbidden);
            await ExpectAsync(adminClient, Balances, HttpStatusCode.Forbidden);

            trace.Commands.Clear();
            var scoped = await PageAsync<StockBalanceResponse>(assigned, $"{Balances}?search={prefix}&pageSize=1");
            Assert.Equal(2, scoped.TotalCount);
            var entry = Assert.Single(scoped.Items);
            Assert.Equal(warehouse.Id, entry.Item.WarehouseId);
            Assert.Equal(("6.876", "1.125", "5.751"), (entry.OnHand, entry.Reserved, entry.Available));
            var reads = trace.Commands.Where(command => command.Contains("[StockBalances]", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, reads.Length);
            Assert.Contains(reads, command => command.Contains("OFFSET", StringComparison.Ordinal));
            var next = await PageAsync<StockBalanceResponse>(assigned, $"{Balances}?search={prefix}&pageSize=1&page=2");
            Assert.Equal(zero.Id, Assert.Single(next.Items).Item.ProductId);
            Assert.Equal("0.000", next.Items[0].OnHand);
            Assert.Equal(0, (await PageAsync<StockBalanceResponse>(assigned, $"{Balances}?warehouseId={hidden.Id:D}")).TotalCount);
            Assert.Equal(0, (await PageAsync<StockBalanceResponse>(assigned, $"{Balances}?departmentId={other.Id:D}")).TotalCount);
            Assert.Equal(3, (await PageAsync<StockBalanceResponse>(byDepartment, $"{Balances}?search={prefix}")).TotalCount);
            var allBalances = await PageAsync<StockBalanceResponse>(all, $"{Balances}?search={prefix}");
            Assert.Equal(4, allBalances.TotalCount);
            Assert.Equal("999999999999999.999", Assert.Single(allBalances.Items, row => row.Item.WarehouseId == hidden.Id).OnHand);

            var path = $"{Movements}?productId={product.Id:D}&from=2035-12-01&to=2035-12-02";
            var history = await PageAsync<StockMovementResponse>(assigned, path);
            Assert.Equal(3, history.TotalCount);
            Assert.Equal(reversal.Id, history.Items[0].Id);
            Assert.Null(history.Items[0].ReversesMovementId);
            Assert.Equal("GoodsReceipt", history.Items[0].SourceType);
            Assert.Equal("-1.250", Assert.Single(history.Items, row => row.Id == issue.Id).QuantityDelta);
            Assert.Equal(Start, Assert.Single(history.Items, row => row.Id == issue.Id).OccurredAt);
            Assert.Contains(history.Items, row => row.Id == tied.Id);
            Assert.Equal(concealed.Id, Assert.Single((await PageAsync<StockMovementResponse>(all, path)).Items,
                row => row.Id == reversal.Id).ReversesMovementId);
            var firstPage = await PageAsync<StockMovementResponse>(assigned, path + "&pageSize=2");
            var nextPage = await PageAsync<StockMovementResponse>(assigned, path + "&pageSize=2&page=2");
            Assert.Equal(history.Items.Select(row => row.Id), firstPage.Items.Concat(nextPage.Items).Select(row => row.Id));
            Assert.Equal(issue.Id, Assert.Single((await PageAsync<StockMovementResponse>(assigned, path + "&movementType=Issue")).Items).Id);
            Assert.Equal(0, (await PageAsync<StockMovementResponse>(assigned, $"{Movements}?warehouseId={inactive.Id:D}")).TotalCount);
            var old = Assert.Single((await PageAsync<StockMovementResponse>(byDepartment,
                $"{Movements}?warehouseId={inactive.Id:D}")).Items);
            Assert.False(old.Item.WarehouseActive);
            Assert.False(old.Item.ProductActive);

            var warehouseOptions = await PageAsync<InventoryOptionResponse>(assigned, $"{Balances}/options?kind=warehouse&search={prefix}");
            Assert.Equal(warehouse.Id, Assert.Single(warehouseOptions.Items).Id);
            var options = await PageAsync<InventoryOptionResponse>(assigned, $"{Balances}/options?kind=product&view=movement");
            Assert.Equal(product.Id, Assert.Single(options.Items).Id);
            Assert.Equal(0, (await PageAsync<InventoryOptionResponse>(assigned,
                $"{Balances}/options?kind=product&view=movement&warehouseId={hidden.Id:D}")).TotalCount);
            var nonStocked = await PageAsync<StockBalanceResponse>(assigned, $"{Balances}?productId={oldProduct.Id:D}");
            Assert.Empty(nonStocked.Items);

            foreach (var url in new[] { $"{Balances}?sort=unknown", $"{Balances}?pageSize=101",
                $"{Movements}?from=2035-02-30", $"{Movements}?from=2035-12-02&to=2035-12-01",
                $"{Movements}?movementType=Reserve", $"{Balances}/options?kind=department" })
                await ExpectAsync(assigned, url, HttpStatusCode.BadRequest);
            using (var spec = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
            {
                foreach (var route in new[] { Balances, Movements, Balances + "/options" })
                    Assert.Equal("get", Assert.Single(spec.RootElement.GetProperty("paths").GetProperty(route).EnumerateObject()).Name);
            }
            var wire = await assigned.GetStringAsync(path, Token);
            Assert.DoesNotContain("\"sourceId\"", wire, StringComparison.Ordinal);
            Assert.DoesNotContain("\"sourceItemId\"", wire, StringComparison.Ordinal);
            Assert.DoesNotContain(concealed.Id.ToString("D"), wire, StringComparison.OrdinalIgnoreCase);

            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [identity].[UserWarehouseAssignments] WHERE UserId={worker.Id} AND WarehouseId={warehouse.Id};
                """, Token);
            Assert.Empty((await PageAsync<StockBalanceResponse>(assigned, Balances)).Items);
            Assert.Equal(0, (await PageAsync<InventoryOptionResponse>(assigned, $"{Balances}/options?kind=warehouse")).TotalCount);
            Assert.Equal(before, await SnapshotAsync());
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE FROM [inventory].[StockMovements] WHERE ProductId IN ({productIds[0]},{productIds[1]},{productIds[2]});
                DELETE FROM [inventory].[StockBalances] WHERE ProductId IN ({productIds[0]},{productIds[1]},{productIds[2]});
                DELETE FROM [identity].[UserWarehouseAssignments] WHERE WarehouseId IN ({fixtureWarehouses[0]},{fixtureWarehouses[1]},{fixtureWarehouses[2]});
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({known[0]},{known[1]},{known[2]},{known[3]});
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({known[0]},{known[1]},{known[2]},{known[3]});
                DELETE FROM [identity].[Users] WHERE Id IN ({known[0]},{known[1]},{known[2]},{known[3]});
                DELETE FROM [organization].[Employees] WHERE Id={employee.Id};
                DELETE FROM [inventory].[Warehouses] WHERE Id IN ({fixtureWarehouses[0]},{fixtureWarehouses[1]},{fixtureWarehouses[2]});
                DELETE FROM [organization].[Departments] WHERE Id IN ({department.Id},{other.Id});
                DELETE FROM [catalog].[Products] WHERE Id IN ({productIds[0]},{productIds[1]},{productIds[2]});
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id={unit.Id};
                COMMIT;
                """, CancellationToken.None);
        }

        HttpClient Client() => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        ApplicationUser MakeUser(string suffix, Guid? employeeId = null) => new()
        {
            UserName = prefix + "-" + suffix,
            Email = prefix + "-" + suffix + "@example.test",
            EmployeeId = employeeId,
            MustChangePassword = false,
            CreatedAt = Start
        };
        Product NewProduct(string suffix) => new(new(prefix + "-" + suffix, "Inventory item " + suffix,
            category.Id, unit.Id, null, 0m), Start, admin.Id);
        StockMovement Move(Warehouse location, Product item, decimal delta, DateTimeOffset when) =>
            new(location.Id, item.Id, delta > 0 ? StockMovementType.Receipt : StockMovementType.Issue, delta, when,
                delta > 0 ? StockMovementSourceType.GoodsReceipt : StockMovementSourceType.StockIssue, Guid.NewGuid(),
                Guid.NewGuid(), StockMovementLeg.Single, null, Start, admin.Id);

        Task<string> SnapshotAsync() => db.Database.SqlQueryRaw<string>("""
            SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(
                (SELECT * FROM [inventory].[StockBalances] ORDER BY WarehouseId,ProductId FOR JSON PATH),
                (SELECT * FROM [inventory].[StockMovements] ORDER BY Id FOR JSON PATH),
                (SELECT COUNT(*) FROM [system].[AuditLogs]),
                (SELECT COUNT(*) FROM [notification].[OutboxMessages]),
                (SELECT COUNT(*) FROM [system].[DocumentCounters]),
                (SELECT COUNT(*) FROM [system].[IdempotencyRecords]))), 2) AS [Value]
            """).SingleAsync(Token);
    }

    private static async Task LoginAsync(HttpClient client, string user, string password)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", Token);
        var cookie = SetCookieHeaderValue.ParseList(csrf.Headers.GetValues("Set-Cookie").ToArray())
            .Single(value => value.Name == "XSRF-TOKEN");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(user, password))
        };
        request.Headers.Add("X-XSRF-TOKEN", cookie.Value.Value);
        using var response = await client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<InventoryPageResponse<T>> PageAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<InventoryPageResponse<T>>(await response.Content.ReadFromJsonAsync<InventoryPageResponse<T>>(Token));
    }

    private static async Task ExpectAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(status, response.StatusCode);
    }

    private sealed class QueryTrace : DbCommandInterceptor
    {
        internal ConcurrentQueue<string> Commands { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Enqueue(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
