using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Contracts.Administration;

namespace OfficeSupply.Api.Controllers.Administration;

internal static class AdministrationMapping
{
    internal static AdministrationQuery ToQuery(this AdministrationListRequest request) =>
        new(request.Page, request.PageSize,
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(), request.Sort == "-name");

    internal static AdministrationPageResponse ToResponse(this AdministrationPage<AdministrationItem> page) =>
        new(page.Items.Select(item => new AdministrationItemResponse(
            item.Id, item.Name, item.Code, item.Details, item.IsActive)).ToArray(), page.Page, page.PageSize, page.TotalCount);

    internal static WarehouseAssignmentResponse ToResponse(this WarehouseAssignmentData warehouse) =>
        new(warehouse.WarehouseId, warehouse.WarehouseCode, warehouse.WarehouseName, warehouse.DepartmentId,
            warehouse.DepartmentName, warehouse.IsActive);
}
