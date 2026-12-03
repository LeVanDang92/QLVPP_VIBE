using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Domain.Procurement;

public static class PurchaseOrderMoney
{
    public const string Currency = QuotationDraft.DefaultCurrency;

    public static decimal LineAmount(decimal quantity, decimal unitPrice)
    {
        if (!RequisitionQuantity.IsValid(quantity))
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must fit positive decimal(18,3).");
        if (!QuotationDraft.IsValidUnitPrice(unitPrice))
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "Unit price must fit positive decimal(19,4).");

        return WithinMoneyRange(decimal.Round(quantity * unitPrice, 0, MidpointRounding.AwayFromZero));
    }

    public static decimal Total(IEnumerable<PurchaseOrderLine> lines)
    {
        var total = 0m;
        foreach (var line in lines)
            total = WithinMoneyRange(total + LineAmount(line.Quantity, line.UnitPrice));
        return total;
    }

    private static decimal WithinMoneyRange(decimal amount) => amount <= QuotationDraft.MaximumUnitPrice
        ? amount
        : throw new OverflowException("The rounded amount exceeds decimal(19,4).");
}
