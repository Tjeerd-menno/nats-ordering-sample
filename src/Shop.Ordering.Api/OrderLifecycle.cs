using Shop.Contracts;
using static Shop.Contracts.OrderStatus;

namespace Shop.Ordering.Api;

/// <summary>
/// The order state machine. Steps may be skipped because a redelivered event can arrive after its
/// successor; nothing moves backwards, and Shipped, Rejected and Cancelled are final.
/// </summary>
public static class OrderLifecycle
{
    public static bool CanMove(OrderStatus from, OrderStatus to) => (from, to) switch
    {
        (Placed, Accepted or Rejected or Packed or Shipped or Cancelled) => true,
        (Accepted, Packed or Shipped or Cancelled) => true,
        (Packed, Shipped) => true,
        _ => false,
    };
}
