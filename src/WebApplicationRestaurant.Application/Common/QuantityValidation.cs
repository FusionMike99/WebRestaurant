namespace WebApplicationRestaurant.Application.Common;

public static class QuantityValidation
{
    public const decimal MinFractionalQuantity = 0.001m;

    public static bool HasValidPrecision(decimal value, int maxDecimalPlaces) =>
        decimal.Round(value, maxDecimalPlaces, MidpointRounding.AwayFromZero) == value;

    public static bool IsValidFractionalQuantity(decimal value, decimal maxQuantity, int maxDecimalPlaces = 3) =>
        value >= MinFractionalQuantity && value <= maxQuantity && HasValidPrecision(value, maxDecimalPlaces);
}
