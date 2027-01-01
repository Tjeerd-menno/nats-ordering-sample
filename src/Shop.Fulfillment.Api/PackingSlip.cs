using System.Globalization;
using System.Text;
using Shop.Contracts;

namespace Shop.Fulfillment.Api;

internal static class PackingSlip
{
    public static string ObjectName(string orderId) => $"{orderId}.txt";

    public static string Render(WarehouseTask task)
    {
        ShippingAddress to = task.ShipTo;
        var text = new StringBuilder()
            .Append("PACKING SLIP\n\n")
            .Append(CultureInfo.InvariantCulture, $"Order:   {task.OrderId}\nPacked:  {task.UpdatedAt:yyyy-MM-dd HH:mm} UTC\n\n")
            .Append(CultureInfo.InvariantCulture, $"Ship to:\n  {to.Recipient}\n  {to.Street}\n  {to.PostalCode} {to.City}\n  {to.Country}\n\n")
            .Append(" Qty  SKU         Item\n");
        foreach (WarehouseTaskLine line in task.Lines)
        {
            text.Append(CultureInfo.InvariantCulture, $"{line.Quantity,4}  {line.Sku,-10}  {line.Name}\n");
        }

        return text.ToString();
    }
}
