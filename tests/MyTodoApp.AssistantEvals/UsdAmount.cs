using System.Globalization;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// The one parser for every amount of the run: the cap and the prices, from the command line and from configuration.
/// Only digits with an optional dot as decimal separator: no thousands separator, sign, exponent or spaces. With
/// <see cref="NumberStyles.Number"/> "0,50" would be read as 50 (a comma is a thousands separator in the invariant
/// culture), so a cap typed in a comma-decimal locale would become 100 times higher.
/// </summary>
internal static class UsdAmount
{
    /// <exception cref="ArgumentException"><paramref name="value"/> is not such a number.</exception>
    public static decimal Parse(string? value, string source) =>
        decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : throw new ArgumentException(
                $"{source}: '{value}' is not an amount. Use a dot as decimal separator, e.g. 0.50; commas are not allowed.");
}
