using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;

namespace OfficeSupply.Application.Tests;

public sealed class CategoryHandlerTests
{
    [Fact]
    public async Task FindAsync_UnknownId_ReturnsNotFound()
    {
        var handler = new CategoryHandler(new RecordingStore());
        var result = await handler.FindAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        Assert.Equal(404, result.Status);
    }

    [Fact]
    public async Task CreateAsync_NormalizesIntentAndRejectsInvalidInputBeforePersistence()
    {
        var store = new RecordingStore();
        var handler = new CategoryHandler(store);
        var token = TestContext.Current.CancellationToken;
        var invalid = await handler.CreateAsync(new(Guid.NewGuid(), "trace", Code: " ", Name: "Paper"), token);
        Assert.Equal(400, invalid.Status);
        Assert.Null(store.Created);

        var valid = await handler.CreateAsync(new(Guid.NewGuid(), "trace", Code: " paper ", Name: " Paper "), token);
        Assert.Equal(201, valid.Status);
        Assert.Equal("PAPER", store.Created?.Code);
        Assert.Equal("Paper", store.Created?.Name);
    }

    private sealed class RecordingStore : ICategoryStore
    {
        public CategoryChange? Created { get; private set; }

        public Task<CategoryData?> FindAsync(Guid id, CancellationToken token) => Task.FromResult<CategoryData?>(null);

        public Task<CategoryResult> CreateAsync(CategoryChange change, CancellationToken token)
        {
            Created = change;
            return Task.FromResult(new CategoryResult(201));
        }

        public Task<AdministrationPage<CategoryData>> ListAsync(CategoryQuery request, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<CategoryResult> UpdateAsync(CategoryChange change, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<CategoryResult> DeactivateAsync(CategoryChange change, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
