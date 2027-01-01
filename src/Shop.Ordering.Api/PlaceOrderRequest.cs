using Shop.Contracts;

namespace Shop.Ordering.Api;

/// <summary>Body of POST /orders. Nullable because JSON may leave anything out; <see cref="Validate"/> first.</summary>
public sealed record PlaceOrderRequest(IReadOnlyList<StockLine?>? Lines, ShippingAddress? ShipTo)
{
    public const int MaxLines = 20;
    public const int MaxQuantity = 99;
    public const int MaxRecipient = 100;
    public const int MaxStreet = 200;
    public const int MaxCity = 100;
    public const int MaxPostalCode = 20;
    public const int MaxCountry = 60;

    /// <summary>Errors per camelCase field path; empty when the order can be placed.</summary>
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();
        if (Lines is not { Count: >= 1 and <= MaxLines })
        {
            errors["lines"] = [$"An order needs 1 to {MaxLines} lines."];
        }
        else
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < Lines.Count; i++)
            {
                string? sku = Lines[i]?.Sku;
                if (sku is null || Catalog.Find(sku) is null)
                {
                    errors[$"lines[{i}].sku"] = ["Unknown product."];
                }
                else if (!seen.Add(sku))
                {
                    errors[$"lines[{i}].sku"] = ["Each product may appear on one line only."];
                }

                if (Lines[i]?.Quantity is not (>= 1 and <= MaxQuantity))
                {
                    errors[$"lines[{i}].quantity"] = [$"Quantity must be 1 to {MaxQuantity}."];
                }
            }
        }

        Check("recipient", ShipTo?.Recipient, MaxRecipient);
        Check("street", ShipTo?.Street, MaxStreet);
        Check("city", ShipTo?.City, MaxCity);
        Check("postalCode", ShipTo?.PostalCode, MaxPostalCode);
        Check("country", ShipTo?.Country, MaxCountry);
        return errors;

        void Check(string field, string? value, int maxLength)
        {
            string? error = string.IsNullOrWhiteSpace(value) ? "This field is required."
                : value.Length > maxLength ? $"Use at most {maxLength} characters."
                : value.Any(char.IsControl) ? "Control characters are not allowed."
                : null;
            if (error is not null)
            {
                errors[$"shipTo.{field}"] = [error];
            }
        }
    }
}
