using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Units;

namespace OfficeSupply.Application.Tests;

public sealed class UnitOfMeasureHandlerTests
{
    [Fact]
    public async Task FindAsync_UnknownId_ReturnsNotFound()
    {
        var handler = new UnitOfMeasureHandler(new RecordingStore());
        var result = await handler.FindAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        Assert.Equal(404, result.Status);
    }

    [Fact]
    public async Task CreateAsync_NormalizesIntentAndRejectsInvalidInputBeforePersistence()
    {
        var store = new RecordingStore();
        var handler = new UnitOfMeasureHandler(store);
        var token = TestContext.Current.CancellationToken;
        var invalid = await handler.CreateAsync(new(Guid.NewGuid(), "trace", Code: " ", Name: "Piece"), token);
        Assert.Equal(400, invalid.Status);
        Assert.Null(store.Created);

        var valid = await handler.CreateAsync(new(Guid.NewGuid(), "trace", Code: " piece ", Name: " Piece "), token);
        Assert.Equal(201, valid.Status);
        Assert.Equal("PIECE", store.Created?.Code);
        Assert.Equal("Piece", store.Created?.Name);
    }

    private sealed class RecordingStore : IUnitOfMeasureStore
    {
        public UnitOfMeasureChange? Created { get; private set; }

        public Task<UnitOfMeasureData?> FindAsync(Guid id, CancellationToken token) => Task.FromResult<UnitOfMeasureData?>(null);

        public Task<UnitOfMeasureResult> CreateAsync(UnitOfMeasureChange change, CancellationToken token)
        {
            Created = change;
            return Task.FromResult(new UnitOfMeasureResult(201));
        }

        public Task<AdministrationPage<UnitOfMeasureData>> ListAsync(UnitOfMeasureQuery request, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<UnitOfMeasureResult> UpdateAsync(UnitOfMeasureChange change, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<UnitOfMeasureResult> DeactivateAsync(UnitOfMeasureChange change, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
