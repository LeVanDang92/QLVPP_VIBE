using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class PurchaseOrderSqlTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2042, 2, 1, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Expected = new(2042, 2, 12);
    private static readonly Guid Actor = Guid.NewGuid();
    private const decimal Price = 99.1234m;

    [Fact]
    public async Task Sql_RoundTripsSnapshotsDatesAndOptionalReferences_IncludingInactiveHistory()
    {
        await using var db = Open();
        var fixture = await SeedAsync(db);
        var store = new PurchaseOrderStore(db);
        var draft = fixture.Draft([fixture.Line(), new(fixture.OtherProduct, 1m, Price, fixture.OtherQuotationItem)]);
        Assert.Null(await store.CheckDraftReferencesAsync(draft, Token));
        var po = store.StageDraft(Number(), draft, Now, Actor);
        var noSources = store.StageDraft(Number(), fixture.Draft([new(fixture.Product, 2m, Price)]), Now, Actor);
        _ = store.StageDraft(Number(), fixture.Draft([fixture.Line() with { QuotationItemId = null }]), Now, Actor);
        await db.SaveChangesAsync(Token);

        await using var reader = Open();
        var orderStore = new PurchaseOrderStore(reader);
        var saved = (await orderStore.LoadAsync(po.Id, Token)).GetValueOrDefault();
        Assert.Equal(8, saved.Version.Length);
        Assert.Equal(PurchaseOrderStatus.Draft, saved.Order.Status);
        Assert.Equal(Expected, saved.Order.ExpectedDate);
        Assert.Null(saved.Order.OrderedAt);
        Assert.Equal(Now, saved.Order.CreatedAt);
        var line = Assert.Single(saved.Order.Items, row => row.ProductId == fixture.Product);
        Assert.Equal((1.234m, Price, (Guid?)fixture.QuotationItem, (Guid?)fixture.PriceId),
            (line.Quantity, line.UnitPrice, line.QuotationItemId, line.PriceId));
        Assert.Equal(8, reader.Entry(line).Property<byte[]>("RowVersion").CurrentValue?.Length);
        var manual = Assert.Single((await orderStore.LoadAsync(noSources.Id, Token)).GetValueOrDefault().Order.Items);
        Assert.Null(manual.PriceId);
        Assert.Null(manual.QuotationItemId);

        var original = await db.Set<SupplierProductPrice>().SingleAsync(row => row.Id == fixture.PriceId, Token);
        original.CloseAt(Expected.AddDays(-1), Now, Actor);
        db.Add(new SupplierProductPrice(fixture.Supplier, fixture.Product, null, 121.9876m, "VND", Expected.AddDays(-1), Now, Actor));
        (await db.Suppliers.SingleAsync(row => row.Id == fixture.Supplier, Token)).Deactivate(Now, Actor);
        (await db.Products.SingleAsync(row => row.Id == fixture.Product, Token)).Deactivate(Now, Actor);
        await db.SaveChangesAsync(Token);
        await using var after = Open();
        var loaded = (await new PurchaseOrderStore(after).LoadAsync(po.Id, Token)).GetValueOrDefault().Order;
        Assert.Equal(Price, Assert.Single(loaded.Items, row => row.ProductId == fixture.Product).UnitPrice);
        Assert.Equal(fixture.Supplier, loaded.SupplierId);

        var orderedAt = Now.AddDays(1);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE procurement.PurchaseOrders SET Status=N'Confirmed', OrderedAt={orderedAt} WHERE Id={po.Id}
            """, Token);
        await using var confirmed = Open();
        var confirmedStore = new PurchaseOrderStore(confirmed);
        var snapshot = (await confirmedStore.LoadAsync(po.Id, Token)).GetValueOrDefault();
        Assert.Equal(orderedAt, snapshot.Order.OrderedAt);
        Assert.Throws<InvalidOperationException>(() => confirmedStore.StageDraftItems(snapshot.Order, snapshot.Version, [], Now, Actor));
    }

    [Fact]
    public async Task Sql_EnforcesUniqueKeysPositiveAmountsVocabularyAndRestrictForeignKeys()
    {
        await using var db = Open();
        var fixture = await SeedAsync(db);
        var store = new PurchaseOrderStore(db);
        var number = Number();
        var po = store.StageDraft(number, fixture.Draft([fixture.Line()]), Now, Actor);
        await db.SaveChangesAsync(Token);
        var missing = Guid.NewGuid();

        await UniqueAsync(db, $"""
            INSERT procurement.PurchaseOrders(Id,Number,SupplierId,WarehouseId,Status,Currency,CreatedAt)
            VALUES(NEWID(),{number},{fixture.Supplier},{fixture.Central},N'Draft','VND',{Now})
            """);
        await UniqueAsync(db, $"""
            INSERT procurement.PurchaseOrderItems(Id,PurchaseOrderId,ProductId,Quantity,UnitPrice,CreatedAt)
            VALUES(NEWID(),{po.Id},{fixture.Product},1,1,{Now})
            """);
        foreach (var status in new[] { "Confirmed", "PartiallyReceived", "Received", "Closed", "Cancelled", "Draft" })
            Assert.Equal(1, await db.Database.ExecuteSqlAsync($"UPDATE procurement.PurchaseOrders SET Status={status} WHERE Id={po.Id}", Token));

        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrders SET Status=N'draft' WHERE Id={po.Id}", "CK_PurchaseOrders_Status");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrders SET Status=N'Pending' WHERE Id={po.Id}", "CK_PurchaseOrders_Status");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrders SET Currency='USD' WHERE Id={po.Id}", "CK_PurchaseOrders_Currency");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET Quantity=0 WHERE PurchaseOrderId={po.Id}", "CK_PurchaseOrderItems_Amounts");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET UnitPrice=-1 WHERE PurchaseOrderId={po.Id}", "CK_PurchaseOrderItems_Amounts");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrders SET SupplierId={missing} WHERE Id={po.Id}", "FK_PurchaseOrders_Suppliers_SupplierId");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrders SET WarehouseId={missing} WHERE Id={po.Id}", "FK_PurchaseOrders_Warehouses_WarehouseId");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET PurchaseOrderId={missing} WHERE PurchaseOrderId={po.Id}", "FK_PurchaseOrderItems_PurchaseOrders_PurchaseOrderId");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET ProductId={missing} WHERE PurchaseOrderId={po.Id}", "FK_PurchaseOrderItems_Products_ProductId");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET QuotationItemId={missing} WHERE PurchaseOrderId={po.Id}", "FK_PurchaseOrderItems_QuotationItems_QuotationItemId");
        await ConstraintAsync(db, $"UPDATE procurement.PurchaseOrderItems SET PriceId={missing} WHERE PurchaseOrderId={po.Id}", "FK_PurchaseOrderItems_SupplierProductPrices_PriceId");

        await ConstraintAsync(db, $"DELETE procurement.PurchaseOrders WHERE Id={po.Id}", "FK_PurchaseOrderItems_PurchaseOrders_PurchaseOrderId");
        await ConstraintAsync(db, $"DELETE supplier.Suppliers WHERE Id={fixture.Supplier}", "FK_PurchaseOrders_Suppliers_SupplierId", false);
        await ConstraintAsync(db, $"DELETE inventory.Warehouses WHERE Id={fixture.Central}", "FK_PurchaseOrders_Warehouses_WarehouseId", false);
        await ConstraintAsync(db, $"DELETE catalog.Products WHERE Id={fixture.Product}", "FK_PurchaseOrderItems_Products_ProductId", false);
        await ConstraintAsync(db, $"DELETE supplier.QuotationItems WHERE Id={fixture.QuotationItem}", "FK_PurchaseOrderItems_QuotationItems_QuotationItemId", false);
        await ConstraintAsync(db, $"DELETE supplier.SupplierProductPrices WHERE Id={fixture.PriceId}", "FK_PurchaseOrderItems_SupplierProductPrices_PriceId");

        var constraints = await db.Database.SqlQueryRaw<string>("""
            SELECT f.name AS [Value] FROM sys.foreign_keys f
            WHERE f.parent_object_id IN (OBJECT_ID(N'procurement.PurchaseOrders'),OBJECT_ID(N'procurement.PurchaseOrderItems'))
                AND f.delete_referential_action=0 AND f.is_disabled=0 AND f.is_not_trusted=0
            """).ToArrayAsync(Token);
        Assert.Equal(6, constraints.Length);
    }

    [Fact]
    public async Task Sql_ValidatesCurrentDraftEligibilityAndExactSourceConsistencySeparatelyFromForeignKeys()
    {
        await using var db = Open();
        var fixture = await SeedAsync(db);
        var store = new PurchaseOrderStore(db);
        var line = fixture.Line();
        var draft = fixture.Draft([line]);
        Assert.Null(await store.CheckDraftReferencesAsync(draft, Token));
        Assert.Null(await store.CheckDraftReferencesAsync(fixture.Draft([line with { PriceId = null }]), Token));
        Assert.Null(await store.CheckDraftReferencesAsync(fixture.Draft([line with { QuotationItemId = null }]), Token));
        Assert.Equal(PurchaseOrderReferenceError.IneligibleWarehouse,
            await store.CheckDraftReferencesAsync(draft with { WarehouseId = fixture.DepartmentWarehouse }, Token));
        Assert.Equal(PurchaseOrderReferenceError.IneligibleSupplier,
            await store.CheckDraftReferencesAsync(draft with { SupplierId = Guid.NewGuid() }, Token));
        Assert.Equal(PurchaseOrderReferenceError.IncompatiblePriceSource,
            await store.CheckDraftReferencesAsync(draft with { SupplierId = fixture.OtherSupplier }, Token));
        foreach (var inconsistent in new[]
        {
            line with { UnitPrice = Price + 0.0001m },
            line with { ProductId = fixture.OtherProduct },
            line with { QuotationItemId = fixture.AlternateQuotationItem },
            line with { QuotationItemId = null, PriceId = Guid.NewGuid() }
        })
            Assert.Equal(PurchaseOrderReferenceError.IncompatiblePriceSource, await store.CheckDraftReferencesAsync(fixture.Draft([inconsistent]), Token));

        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.OtherUnit} WHERE Id={fixture.Product}", Token);
        Assert.Equal(PurchaseOrderReferenceError.IncompatiblePriceSource, await store.CheckDraftReferencesAsync(draft, Token));
        Assert.Equal(PurchaseOrderReferenceError.IncompatiblePriceSource,
            await store.CheckDraftReferencesAsync(fixture.Draft([line with { QuotationItemId = null }]), Token));
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.UnitsOfMeasure SET IsActive=0 WHERE Id={fixture.OtherUnit}", Token);
        Assert.Equal(PurchaseOrderReferenceError.IneligibleProductOrUnit, await store.CheckDraftReferencesAsync(draft, Token));
    }

    [Fact]
    public async Task Sql_AdvancesHeaderVersionForSameClockItemChangesAndPreventsStaleIndependentWrite()
    {
        await using var db = Open();
        var fixture = await SeedAsync(db);
        var store = new PurchaseOrderStore(db);
        var line = fixture.Line();
        var order = store.StageDraft(Number(), fixture.Draft([line]), Now, Actor);
        await db.SaveChangesAsync(Token);

        await using (var first = Open())
        await using (var second = Open())
        {
            var left = new PurchaseOrderStore(first);
            var right = new PurchaseOrderStore(second);
            var old = (await left.LoadAsync(order.Id, Token)).GetValueOrDefault();
            var stale = (await right.LoadAsync(order.Id, Token)).GetValueOrDefault();
            left.StageDraftItems(old.Order, old.Version, [line with { Quantity = 2m }], Now, Actor);
            await first.SaveChangesAsync(Token);
            var current = (await left.LoadAsync(order.Id, Token)).GetValueOrDefault();
            Assert.False(old.Version.SequenceEqual(current.Version));
            // Change a different child set to require the aggregate token to reject the write.
            right.StageDraftItems(stale.Order, stale.Version, [line, new(fixture.OtherProduct, 1m, 1m)], Now, Actor);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Token));
        }

        await using var winner = Open();
        var winnerStore = new PurchaseOrderStore(winner);
        var committed = (await winnerStore.LoadAsync(order.Id, Token)).GetValueOrDefault();
        Assert.Equal(2m, Assert.Single(committed.Order.Items).Quantity);
        winnerStore.StageDraftItems(committed.Order, committed.Version, [line with { Quantity = 3m }], Now, Actor);
        Assert.Equal(Now, committed.Order.UpdatedAt);
        await winner.SaveChangesAsync(Token);
        var final = (await winnerStore.LoadAsync(order.Id, Token)).GetValueOrDefault();
        Assert.False(committed.Version.SequenceEqual(final.Version));
        Assert.Equal(3m, Assert.Single(final.Order.Items).Quantity);
        Assert.Throws<DbUpdateConcurrencyException>(() => winnerStore.StageDraftItems(final.Order, committed.Version, [], Now, Actor));
    }

    [Fact]
    public async Task Sql_SavesAndRollsBackBothRowsThroughTheOwningTransactionAndSupportsKnownSchema()
    {
        await using var db = Open();
        var fixture = await SeedAsync(db);
        var store = new PurchaseOrderStore(db);
        var draft = fixture.Draft([fixture.Line()]);
        var order = store.StageDraft(Number(), draft, Now, Actor);
        await using var observer = Open();
        Assert.Null(await new PurchaseOrderStore(observer).LoadAsync(order.Id, Token));
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, Token))
        {
            await db.SaveChangesAsync(Token);
            await tx.RollbackAsync(Token);
        }
        Assert.False(await observer.Set<PurchaseOrderItem>().AnyAsync(row => row.PurchaseOrderId == order.Id, Token));
        Assert.Null(await new PurchaseOrderStore(observer).LoadAsync(order.Id, Token));

        await using var writer = Open();
        var committed = new PurchaseOrderStore(writer).StageDraft(Number(), draft, Now, Actor);
        await using (var tx = await writer.Database.BeginTransactionAsync(IsolationLevel.Serializable, Token))
        {
            await writer.SaveChangesAsync(Token);
            await tx.CommitAsync(Token);
        }
        Assert.Single((await new PurchaseOrderStore(observer).LoadAsync(committed.Id, Token)).GetValueOrDefault().Order.Items);
        Assert.True(await RequisitionCancellationBoundary.SupportsReservationsAsync(observer, Token));
        Assert.True(await RequisitionCancellationBoundary.CanCancelAsync(observer, Guid.NewGuid(), Token));
    }

    private static async Task ConstraintAsync(OfficeSupplyDbContext db, FormattableString statement, string name, bool checkName = true)
    {
        var error = await Assert.ThrowsAsync<SqlException>(async () => await db.Database.ExecuteSqlAsync(statement, Token));
        Assert.Equal(547, error.Number);
        if (checkName) Assert.Contains(name, error.Message);
    }

    private static async Task UniqueAsync(OfficeSupplyDbContext db, FormattableString statement)
    {
        var error = await Assert.ThrowsAsync<SqlException>(async () => await db.Database.ExecuteSqlAsync(statement, Token));
        Assert.Contains(error.Number, new[] { 2601, 2627 });
    }

    private static OfficeSupplyDbContext Open()
    {
        var value = Environment.GetEnvironmentVariable("QLVPP_SQL_PURCHASE_ORDER_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(value), "Requires a dedicated purchase-order LocalDB catalog.");
        var target = new SqlConnectionStringBuilder(value);
        Assert.Matches(@"^\(localdb\)\\QLVPP_S45_[a-f0-9]{8}$", target.DataSource);
        Assert.Matches("^QLVPP_S55_[a-f0-9]{10}_(Clean|Upgrade)$", target.InitialCatalog);
        return new(new DbContextOptionsBuilder<OfficeSupplyDbContext>()
            .UseSqlServer(target.ConnectionString, sql => sql.UseCompatibilityLevel(130)).Options);
    }

    private static string Number() => $"PO-{Guid.NewGuid():N}"[..25];

    private static async Task<Fixture> SeedAsync(OfficeSupplyDbContext db)
    {
        var code = Number();
        var supplier = new Supplier(new(code, "PO supplier", null, null, null), Now, Actor);
        var otherSupplier = new Supplier(new(code + "-O", "Other supplier", null, null, null), Now, Actor);
        var category = new Category(code, "PO category", Now, Actor);
        var unit = new UnitOfMeasure(code, "Primary unit", Now, Actor);
        var otherUnit = new UnitOfMeasure(code + "-O", "Other unit", Now, Actor);
        var product = new Product(new(code, "PO product", category.Id, unit.Id, null, 0m), Now, Actor);
        var otherProduct = new Product(new(code + "-O", "Other product", category.Id, unit.Id, null, 0m), Now, Actor);
        var dep = new Department(code, "PO department", Now, Actor);
        var warehouse = new Warehouse(code, "Department warehouse", dep.Id, Now, Actor);
        var central = await db.Warehouses.Where(row => row.DepartmentId == null && row.IsActive).Select(row => row.Id).SingleAsync(Token);
        var quotation = new Quotation(Number(), new(supplier.Id, Expected, "VND", null,
            [new(product.Id, unit.Id, 10m, Price), new(otherProduct.Id, unit.Id, 10m, Price)]), Now, Actor);
        var firstItem = quotation.Items.Single(row => row.ProductId == product.Id);
        var otherItem = quotation.Items.Single(row => row.ProductId == otherProduct.Id);
        var alternate = new Quotation(Number(), new(supplier.Id, Expected, "VND", null,
            [new(product.Id, unit.Id, 10m, Price)]), Now, Actor);
        var price = new SupplierProductPrice(supplier.Id, product.Id, firstItem.Id, Price, "VND", Expected.AddDays(-2), Now, Actor);
        db.AddRange(supplier, otherSupplier, category, unit, otherUnit, product, otherProduct, dep, warehouse, quotation, alternate, price);
        await db.SaveChangesAsync(Token);
        return new(supplier.Id, otherSupplier.Id, central, warehouse.Id, product.Id, otherProduct.Id, otherUnit.Id,
            firstItem.Id, otherItem.Id, alternate.Items.Single().Id, price.Id);
    }

    private sealed record Fixture(Guid Supplier, Guid OtherSupplier, Guid Central, Guid DepartmentWarehouse, Guid Product,
        Guid OtherProduct, Guid OtherUnit, Guid QuotationItem, Guid OtherQuotationItem, Guid AlternateQuotationItem, Guid PriceId)
    {
        internal PurchaseOrderDraft Draft(IReadOnlyList<PurchaseOrderLine> items) => new(Supplier, Central, "VND", Expected, "PO test", items);
        internal PurchaseOrderLine Line() => new(Product, 1.234m, Price, QuotationItem, PriceId);
    }
}
