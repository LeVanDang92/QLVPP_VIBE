using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Domain.Tests;

public sealed class QuotationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _supplier = Guid.NewGuid();
    private readonly Guid _product = Guid.NewGuid();
    private readonly Guid _unit = Guid.NewGuid();

    [Fact]
    public void Draft_WithoutLinesAndPastDate_UsesVndAndImmutableNumber()
    {
        var quotation = new Quotation("QTN-202612-000001", Draft([]), Now, _actor);
        Assert.Equal((QuotationStatus.Draft, "VND", new DateOnly(2020, 1, 1)),
            (quotation.Status, quotation.Currency, quotation.ValidUntil));
        Assert.Empty(quotation.Items);
        Assert.Equal(7, quotation.Id.Version);
        Assert.Equal((Now, _actor), (quotation.CreatedAt, quotation.CreatedBy));
    }

    [Fact]
    public void Draft_InvalidPrecisionCurrencyOrDuplicateProduct_RejectsTheAggregate()
    {
        var line = new QuotationLine(_product, _unit, 1, 1000);
        foreach (var invalid in new[]
        {
            Draft([line, line]), Draft([line with { Quantity = 0 }]), Draft([line with { Quantity = 1.0001m }]),
            Draft([line with { UnitPrice = 0 }]), Draft([line with { UnitPrice = 1.00001m }]),
            Draft([line with { UnitPrice = QuotationDraft.MaximumUnitPrice + 0.0001m }]),
            Draft([line]) with { Currency = "USD" }
        })
            Assert.Throws<ArgumentException>(() => new Quotation("QTN-202612-000001", invalid, Now, _actor));
    }

    [Fact]
    public void ReplaceDraft_KeepsLineIdentityAndRejectsBaseUnitOverwrite()
    {
        var line = new QuotationLine(_product, _unit, 1.125m, 125.0125m);
        var quotation = new Quotation("QTN-202612-000001", Draft([line]), Now, _actor);
        var prior = Assert.Single(quotation.Items);
        Assert.Empty(quotation.ReplaceDraft(Draft([line with { UnitPrice = 200 }]), Now.AddMinutes(1), _actor));
        Assert.Same(prior, Assert.Single(quotation.Items));
        Assert.Equal(200m, prior.UnitPrice);
        Assert.Equal(Now, prior.CreatedAt);
        Assert.Throws<ArgumentException>(() => quotation.ReplaceDraft(
            Draft([line with { UnitOfMeasureId = Guid.NewGuid() }]), Now, _actor));
        Assert.Same(prior, Assert.Single(quotation.ReplaceDraft(Draft([]), Now, _actor)));
        Assert.Empty(quotation.Items);
    }

    [Fact]
    public void Apply_RequiresCompleteUnexpiredContentAndFreezesSubmittedAndAcceptedItems()
    {
        var expiry = new DateOnly(2020, 1, 1);
        var quote = new Quotation("QTN-202612-000001", Draft([]), Now, _actor);
        Assert.Equal(QuotationActionError.Incomplete, quote.Apply(QuotationAction.Submit, expiry, Now, _actor));
        var line = new QuotationLine(_product, _unit, 1.125m, 125.0125m);
        quote.ReplaceDraft(Draft([line]), Now, _actor);
        var original = Assert.Single(quote.Items);
        Assert.Equal(QuotationActionError.InvalidState, quote.Apply(QuotationAction.Accept, expiry, Now, _actor));
        Assert.Equal(QuotationActionError.Expired, quote.Apply(QuotationAction.Submit, expiry.AddDays(1), Now, _actor));
        Assert.Null(quote.Apply(QuotationAction.Submit, expiry, Now, _actor));
        Assert.Equal(QuotationStatus.Submitted, quote.Status);
        Assert.Throws<InvalidOperationException>(() => quote.ReplaceDraft(Draft([]), Now, _actor));
        Assert.Throws<NotSupportedException>(() => Assert.IsAssignableFrom<IList<QuotationItem>>(quote.Items).Clear());
        Assert.Equal(QuotationActionError.Expired, quote.Apply(QuotationAction.Accept, expiry.AddDays(1), Now, _actor));
        Assert.Null(quote.Apply(QuotationAction.Accept, expiry, Now, _actor));
        Assert.Equal(QuotationStatus.Accepted, quote.Status);
        Assert.Throws<InvalidOperationException>(() => quote.ReplaceDraft(Draft([line with { UnitPrice = 500m }]), Now, _actor));
        Assert.Same(original, Assert.Single(quote.Items));
        Assert.Equal((line.Quantity, line.UnitPrice), (original.Quantity, original.UnitPrice));
        Assert.All(Enum.GetValues<QuotationAction>(), action =>
            Assert.Equal(QuotationActionError.InvalidState, quote.Apply(action, expiry, Now, _actor)));
    }

    [Fact]
    public void Apply_RejectAndCancelRemainAvailableAfterExpiryAndPreserveTerminalHistory()
    {
        var expiry = new DateOnly(2020, 1, 1);
        var line = new QuotationLine(_product, _unit, 1m, 2m);
        var submitted = new Quotation("QTN-202612-000001", Draft([line]), Now, _actor);
        Assert.Null(submitted.Apply(QuotationAction.Submit, expiry, Now, _actor));
        Assert.Null(submitted.Apply(QuotationAction.Reject, expiry.AddDays(3), Now, _actor));
        Assert.Equal(QuotationStatus.Rejected, submitted.Status);
        var draft = new Quotation("QTN-202612-000002", Draft([]), Now, _actor);
        Assert.Null(draft.Apply(QuotationAction.Cancel, expiry.AddDays(3), Now, _actor));
        Assert.Equal(QuotationStatus.Cancelled, draft.Status);
        foreach (var state in new[] { submitted, draft })
            Assert.All(Enum.GetValues<QuotationAction>(), action =>
                Assert.Equal(QuotationActionError.InvalidState, state.Apply(action, expiry, Now, _actor)));
    }

    private QuotationDraft Draft(IReadOnlyList<QuotationLine> lines) => new(_supplier, new(2020, 1, 1), null, null, lines);
}
