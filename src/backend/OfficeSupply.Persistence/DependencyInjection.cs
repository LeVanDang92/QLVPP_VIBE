using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Features.Products;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Application.Features.Suppliers;
using OfficeSupply.Application.Features.Units;
using OfficeSupply.Application.Features.Warehouses;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Persistence.Catalog;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Inventory;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Persistence;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        services.AddDbContext<OfficeSupplyDbContext>((serviceProvider, options) =>
            options.UseSqlServer(
                serviceProvider.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection"),
                sql => sql.UseCompatibilityLevel(OfficeSupplyDbContext.RequiredSqlCompatibilityLevel)));

        services.AddHealthChecks()
            .AddCheck<SqlReadinessCheck>("sql-server", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
        services.AddScoped<InitialAdministratorProvisioner>();
        services.AddScoped<UserSessionStore>();
        services.AddScoped<IPermissionReader, PermissionReader>();
        services.AddScoped<IAdministrationQueries, AdministrationQueries>();
        services.AddScoped<IDepartmentManagerWriter, DepartmentManagerWriter>();
        services.AddScoped<IAuditReader, AuditReader>();
        services.AddScoped<IAdministrationWriter, AdministrationWriter>();
        services.AddScoped<IdentityAdministration>();
        services.AddScoped<OrganizationAdministration>();
        services.AddScoped<IdempotencyStore>();
        services.AddScoped<IDocumentNumberGenerator, SqlDocumentNumberGenerator>();
        services.AddScoped<IOutboxWriter, SqlOutboxWriter>();
        services.AddScoped<IOrderCycleStore, OrderCycleStore>();
        services.AddScoped<IRequisitionStore, RequisitionStore>();
        services.AddScoped<IShortageQueries, ShortageQueries>();
        services.AddScoped<ICategoryStore, CategoryStore>();
        services.AddScoped<IUnitOfMeasureStore, UnitOfMeasureStore>();
        services.AddScoped<IProductStore, ProductStore>();
        services.AddScoped<ISupplierStore, SupplierStore>();
        services.AddScoped<ISupplierPriceStore, SupplierPriceStore>();
        services.AddScoped<IQuotationStore, QuotationStore>();
        services.AddScoped<IPurchaseOrderStore, PurchaseOrderStore>();
        services.AddScoped<IPurchaseOrderDraftStore, PurchaseOrderDraftStore>();
        services.AddScoped<IWarehouseStore, WarehouseStore>();
        services.AddScoped<IStockBalanceReader, StockBalanceReader>();
        services.AddScoped<IStockMovementStore, StockMovementStore>();
        services.AddScoped<IInventoryTransaction, InventoryTransaction>();
        services.AddScoped<IInventoryQueries, InventoryQueries>();
        services.AddScoped<IStockReservationStore, StockReservationStore>();

        return services;
    }
}
