using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Suppliers;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Tests;

public sealed class SupplierHandlerTests
{
    [Fact]
    public async Task CreateAsync_InvalidEmailIsRejectedAndEmptyContactsAreCanonicalizedBeforePersistence()
    {
        var store = new RecordingStore();
        var handler = new SupplierHandler(store);
        var ct = TestContext.Current.CancellationToken;
        var change = new SupplierChange(Guid.NewGuid(), "test", Values:
            new SupplierValues(" sup-01 ", " Công ty A ", "invalid", null, null));

        var rejected = await handler.CreateAsync(change, ct);
        Assert.Equal("INVALID_SUPPLIER_EMAIL", rejected.Code);
        Assert.Null(store.Created);

        var saved = await handler.CreateAsync(change with
        {
            Values = new SupplierValues(" sup-01 ", " Công ty A ", " ", "", "\t")
        }, ct);
        Assert.Equal(201, saved.Status);
        Assert.Equal(new SupplierValues("SUP-01", "Công ty A", null, null, null), store.Created?.Values);
    }

    private sealed class RecordingStore : ISupplierStore
    {
        public SupplierChange? Created { get; private set; }

        public Task<AdministrationPage<SupplierData>> ListAsync(SupplierQuery request, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<SupplierData?> FindAsync(Guid id, CancellationToken token) => throw new NotSupportedException();

        public Task<SupplierResult> CreateAsync(SupplierChange change, CancellationToken token)
        {
            Created = change;
            return Task.FromResult(new SupplierResult(201));
        }

        public Task<SupplierResult> UpdateAsync(SupplierChange change, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<SupplierResult> DeactivateAsync(SupplierChange change, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
