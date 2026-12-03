namespace OfficeSupply.Application.Features.Products;

public static class ProductReferences
{
    public static bool IsSelectable(bool active, Guid requested, Guid? current) => active || current == requested;
}
