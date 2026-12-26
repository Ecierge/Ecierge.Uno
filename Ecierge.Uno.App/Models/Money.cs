namespace Ecierge.Uno.App.Models;

using System.Globalization;

/// <summary>
/// An amount of money: a value object, which is equal to any other one with the same amount and currency.
/// </summary>
/// <param name="Amount">Gets the number of units of the currency.</param>
/// <param name="Currency">Gets the ISO 4217 code of the currency.</param>
public readonly record struct Money(decimal Amount, string Currency)
{
    /// <summary>
    /// The text of an editable box, which shows no <c>ItemTemplate</c>.
    /// </summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Amount} {Currency}");
}
