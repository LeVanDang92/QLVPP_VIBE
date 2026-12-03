using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Domain.Tests;

public sealed class StockReservationTests
{
    [Fact]
    public void Create_PreservesIdentityAndDerivesEntireQuantityAsHeld()
    {
        var item = Guid.NewGuid();
        var warehouse = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2030, 2, 1, 7, 0, 0, TimeSpan.FromHours(7));
        var reservation = new StockReservation(item, warehouse, 9.125m, now, actor);

        Assert.NotEqual(Guid.Empty, reservation.Id);
        Assert.Equal((item, warehouse), (reservation.RequisitionItemId, reservation.WarehouseId));
        Assert.Equal((9.125m, 0m, 0m, 9.125m), (reservation.Quantity, reservation.ConsumedQuantity,
            reservation.ReleasedQuantity, reservation.ActiveHeld));
        Assert.Equal(TimeSpan.Zero, reservation.CreatedAt.Offset);
        Assert.Equal(actor, reservation.CreatedBy);
        foreach (var invalid in new[] { 0m, -1m, 0.0001m, 1000000000000000m })
            Assert.Throws<ArgumentOutOfRangeException>(() => new StockReservation(item, warehouse, invalid, now, actor));
    }

    [Fact]
    public void Reserve_UsesExactAvailableLimitAndPreservesOnHand()
    {
        var warehouse = Guid.NewGuid();
        var product = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2030, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var balance = new StockBalance(warehouse, product, 4.125m, 1m, now, actor);

        Assert.Throws<ArgumentOutOfRangeException>(() => balance.Reserve(3.126m, now, actor));
        Assert.Equal(1m, balance.Reserved);
        balance.Reserve(3.125m, now, actor);
        Assert.Equal((4.125m, 4.125m, 0m), (balance.OnHand, balance.Reserved, balance.Available));
        Assert.Equal(actor, balance.UpdatedBy);
    }

    [Fact]
    public void Release_AllHeldPreservesQuantityAndRejectsSecondRelease()
    {
        var actor = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch;
        var reservation = new StockReservation(Guid.NewGuid(), Guid.NewGuid(), 3.125m, now, actor);
        reservation.ReleaseAll(now.AddMinutes(1), actor);
        Assert.Equal((3.125m, 0m, 3.125m, 0m), (reservation.Quantity, reservation.ConsumedQuantity,
            reservation.ReleasedQuantity, reservation.ActiveHeld));
        Assert.Throws<InvalidOperationException>(() => reservation.ReleaseAll(now.AddMinutes(2), actor));
    }

    [Fact]
    public void ReleaseReserved_OnlyDecreasesHeldBalanceWithinExactLimit()
    {
        var actor = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch;
        var balance = new StockBalance(Guid.NewGuid(), Guid.NewGuid(), 4.125m, 1.125m, now, actor);
        foreach (var invalid in new[] { 0m, -1m, 1.1251m, 2m })
            Assert.Throws<ArgumentOutOfRangeException>(() => balance.ReleaseReserved(invalid, now, actor));
        balance.ReleaseReserved(1.125m, now.AddMinutes(1), actor);
        Assert.Equal((4.125m, 0m, 4.125m), (balance.OnHand, balance.Reserved, balance.Available));
    }
}
