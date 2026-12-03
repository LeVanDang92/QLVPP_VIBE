using Microsoft.Extensions.DependencyInjection;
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

namespace OfficeSupply.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<CategoryHandler>();
        services.AddScoped<UnitOfMeasureHandler>();
        services.AddScoped<ProductHandler>();
        services.AddScoped<SupplierHandler>();
        services.AddScoped<SupplierPriceHandler>();
        services.AddScoped<QuotationHandler>();
        services.AddScoped<PurchaseOrderHandler>();
        services.AddScoped<WarehouseAccess>();
        services.AddScoped<WarehouseHandler>();
        services.AddScoped<InventoryQueryHandler>();
        services.AddScoped<StockReservationHandler>();
        services.AddScoped<OrderCycleHandler>();
        services.AddScoped<RequisitionAccess>();
        services.AddScoped<RequisitionHandler>();
        services.AddScoped<ShortageHandler>();
        return services;
    }
}
