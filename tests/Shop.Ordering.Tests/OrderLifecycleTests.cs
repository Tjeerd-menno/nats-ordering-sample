using Shop.Contracts;
using Shop.Ordering.Api;

namespace Shop.Ordering.Tests;

public sealed class OrderLifecycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly ShippingAddress Address = new("Carla", "Main 1", "Utrecht", "3500 AA", "Netherlands");

    private static readonly HashSet<(OrderStatus, OrderStatus)> Allowed =
    [
        (OrderStatus.Placed, OrderStatus.Accepted),
        (OrderStatus.Placed, OrderStatus.Rejected),
        (OrderStatus.Placed, OrderStatus.Packed),
        (OrderStatus.Placed, OrderStatus.Shipped),
        (OrderStatus.Placed, OrderStatus.Cancelled),
        (OrderStatus.Accepted, OrderStatus.Packed),
        (OrderStatus.Accepted, OrderStatus.Shipped),
        (OrderStatus.Accepted, OrderStatus.Cancelled),
        (OrderStatus.Packed, OrderStatus.Shipped),
    ];

    public static TheoryData<OrderStatus, OrderStatus> EveryPair()
    {
        var pairs = new TheoryData<OrderStatus, OrderStatus>();
        foreach (OrderStatus from in Enum.GetValues<OrderStatus>())
        {
            foreach (OrderStatus to in Enum.GetValues<OrderStatus>())
            {
                pairs.Add(from, to);
            }
        }

        return pairs;
    }

    [Theory]
    [MemberData(nameof(EveryPair))]
    public void Only_listed_moves_are_allowed(OrderStatus from, OrderStatus to) =>
        OrderLifecycle.CanMove(from, to).ShouldBe(Allowed.Contains((from, to)));

    [Fact]
    public void Placing_prices_lines_from_the_catalog()
    {
        Order order = OrderEntity.Place("carla", [new("MUG-001", 2), new("KBD-006", 1)], Address, Now).ToContract();

        order.Total.ShouldBe(148.00m);
        order.Lines.ShouldBe([new("MUG-001", "Enamel mug", 2, 14.50m), new("KBD-006", "Mechanical keyboard", 1, 119.00m)]);
        order.Status.ShouldBe(OrderStatus.Placed);
        order.History.ShouldHaveSingleItem().Status.ShouldBe(OrderStatus.Placed);
    }

    [Fact]
    public void A_refused_move_changes_nothing()
    {
        OrderEntity order = OrderEntity.Place("carla", [new("MUG-001", 1)], Address, Now);
        order.TryMove(OrderStatus.Cancelled, Now.AddMinutes(1), "Changed my mind").ShouldBeTrue();

        order.TryMove(OrderStatus.Packed, Now.AddMinutes(2)).ShouldBeFalse();

        Order result = order.ToContract();
        result.Status.ShouldBe(OrderStatus.Cancelled);
        result.StatusReason.ShouldBe("Changed my mind");
        result.UpdatedAt.ShouldBe(Now.AddMinutes(1));
        result.History.Count.ShouldBe(2);
    }
}
