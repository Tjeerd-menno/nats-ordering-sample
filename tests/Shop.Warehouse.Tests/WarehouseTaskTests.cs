using Shop.Contracts;
using Shop.Fulfillment.Api;

namespace Shop.Warehouse.Tests;

public sealed class WarehouseTaskTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Start.AddHours(1);

    [Fact]
    public void A_reserved_order_is_packed_and_shipped()
    {
        WarehouseTask task = InState(FulfillmentStatus.ReadyToPack);

        task.TryPack("wes", Later).ShouldBeTrue();
        task.ToContract().ShouldSatisfyAllConditions(
            packed => packed.Status.ShouldBe(FulfillmentStatus.Packed),
            packed => packed.HandledBy.ShouldBe("wes"),
            packed => packed.TrackingNumber.ShouldBeNull());

        task.TryShip("maya", "PostNL", Later).ShouldBeTrue();
        task.ToContract().ShouldSatisfyAllConditions(
            shipped => shipped.Status.ShouldBe(FulfillmentStatus.Shipped),
            shipped => shipped.HandledBy.ShouldBe("maya"),
            shipped => shipped.Carrier.ShouldBe("PostNL"),
            shipped => shipped.TrackingNumber.ShouldNotBeNullOrWhiteSpace(),
            shipped => shipped.CreatedAt.ShouldBe(Start),
            shipped => shipped.UpdatedAt.ShouldBe(Later));
    }

    [Theory]
    [InlineData(FulfillmentStatus.ReadyToPack, true, false, true)]
    [InlineData(FulfillmentStatus.Packed, false, true, true)]
    [InlineData(FulfillmentStatus.Shipped, false, false, false)]
    [InlineData(FulfillmentStatus.Rejected, false, false, false)]
    [InlineData(FulfillmentStatus.Cancelled, false, false, false)]
    public void Only_the_listed_transitions_are_allowed(FulfillmentStatus from, bool pack, bool ship, bool cancel)
    {
        Check(task => task.TryPack("x", Later), pack);
        Check(task => task.TryShip("x", "x", Later), ship);
        Check(task => task.TryCancel("x", Later), cancel);

        void Check(Func<WarehouseTask, bool> transition, bool allowed)
        {
            WarehouseTask task = InState(from);
            string before = Describe(task);
            transition(task).ShouldBe(allowed);
            (Describe(task) != before).ShouldBe(allowed);
        }
    }

    [Fact]
    public void An_order_without_stock_starts_as_rejected_with_the_reason()
    {
        WarehouseTask task = InState(FulfillmentStatus.Rejected);

        task.Status.ShouldBe(FulfillmentStatus.Rejected);
        task.Reason.ShouldBe("No stock");
    }

    private static WarehouseTask InState(FulfillmentStatus status)
    {
        var task = WarehouseTask.Create(WarehouseFixture.Placed("order-1", new StockLine("MUG-001", 2)),
            status == FulfillmentStatus.Rejected ? "No stock" : null, Start);
        if (status is FulfillmentStatus.Packed or FulfillmentStatus.Shipped)
        {
            task.TryPack("wes", Start).ShouldBeTrue();
        }

        if (status == FulfillmentStatus.Shipped)
        {
            task.TryShip("wes", "PostNL", Start).ShouldBeTrue();
        }

        if (status == FulfillmentStatus.Cancelled)
        {
            task.TryCancel("Cancelled", Start).ShouldBeTrue();
        }

        return task;
    }

    private static string Describe(WarehouseTask task) => System.Text.Json.JsonSerializer.Serialize(task.ToContract());
}
