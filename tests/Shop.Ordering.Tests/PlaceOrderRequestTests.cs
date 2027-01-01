using Shop.Contracts;
using Shop.Ordering.Api;

namespace Shop.Ordering.Tests;

public sealed class PlaceOrderRequestTests
{
    private static readonly PlaceOrderRequest Valid =
        new([new("MUG-001", 1), new("TEE-002", 99)], new("Carla", "Main 1", "Utrecht", "3500 AA", "Netherlands"));

    [Fact]
    public void A_complete_order_is_valid() => Valid.Validate().ShouldBeEmpty();

    [Fact]
    public void An_empty_body_reports_every_field() =>
        new PlaceOrderRequest(null, null).Validate().Keys.ShouldBe(
            ["lines", "shipTo.recipient", "shipTo.street", "shipTo.city", "shipTo.postalCode", "shipTo.country"], ignoreOrder: true);

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void The_number_of_lines_is_limited(int count) =>
        (Valid with { Lines = [.. Enumerable.Repeat(new StockLine("MUG-001", 1), count)] }).Validate().Keys.ShouldBe(["lines"]);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(99, true)]
    [InlineData(100, false)]
    public void Quantity_is_1_to_99(int quantity, bool valid) =>
        (Valid with { Lines = [new("MUG-001", quantity)] }).Validate().ContainsKey("lines[0].quantity").ShouldBe(!valid);

    [Fact]
    public void Unknown_duplicate_and_missing_products_are_refused() =>
        (Valid with { Lines = [new("MUG-001", 1), new("NOPE", 1), new("MUG-001", 1), null] }).Validate().Keys.ShouldBe(
            ["lines[1].sku", "lines[2].sku", "lines[3].sku", "lines[3].quantity"], ignoreOrder: true);

    [Theory]
    [InlineData("  ")]
    [InlineData("Utrecht\0")]
    [InlineData("A city name that goes on and on, far beyond anything a carrier could ever print on a parcel label for delivery")]
    public void Unusable_address_text_is_refused(string city) =>
        (Valid with { ShipTo = Valid.ShipTo! with { City = city } }).Validate().Keys.ShouldBe(["shipTo.city"]);
}
