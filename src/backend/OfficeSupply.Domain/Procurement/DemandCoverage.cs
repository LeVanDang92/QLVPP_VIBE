namespace OfficeSupply.Domain.Procurement;

public readonly record struct DemandCoverage(decimal Fulfilled, decimal Reserved, decimal OpenPurchase)
{
    public bool TryGetShortage(decimal requested, out decimal shortage)
    {
        shortage = 0m;
        if (!RequisitionQuantity.IsValid(requested) || !IsComponentValid(Fulfilled) ||
            !IsComponentValid(Reserved) || !IsComponentValid(OpenPurchase))
            return false;

        var coverage = Fulfilled + Reserved + OpenPurchase;
        if (coverage > requested)
            return false;

        shortage = requested - coverage;
        return true;
    }

    private static bool IsComponentValid(decimal value) => value == 0m || RequisitionQuantity.IsValid(value);
}
