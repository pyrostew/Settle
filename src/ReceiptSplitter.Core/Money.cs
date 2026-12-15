using System.Globalization;

namespace ReceiptSplitter.Core;

public static class Money
{
    /// <summary>
    /// Rounds each value to 2 decimal places such that the rounded values add up to the rounded sum of the
    /// originals (largest remainder method). Ties go to the earliest entries.
    /// </summary>
    public static IReadOnlyList<decimal> RoundPreservingTotal(IReadOnlyList<decimal> exactValues)
    {
        if (exactValues.Count == 0)
        {
            return [];
        }

        var target = Math.Round(exactValues.Sum(), 2, MidpointRounding.AwayFromZero);
        // Multiplying by 0.01m (rather than dividing by 100) keeps a scale of 2, so 5.5 is stored as 5.50.
        var floored = exactValues.Select(v => Math.Floor(v * 100m) * 0.01m).ToArray();
        var remainingCents = (int)Math.Round((target - floored.Sum()) * 100m);

        var order = exactValues
            .Select((value, index) => (Index: index, Remainder: value - floored[index]))
            .OrderByDescending(x => x.Remainder)
            .ThenBy(x => x.Index)
            .Select(x => x.Index)
            .ToArray();

        for (var i = 0; i < remainingCents; i++)
        {
            floored[order[i % order.Length]] += 0.01m;
        }

        return floored;
    }

    public static string Format(decimal amount, string currencySymbol)
    {
        var text = $"{currencySymbol}{Math.Abs(amount).ToString("N2", CultureInfo.CurrentCulture)}";
        return amount < 0 ? $"-{text}" : text;
    }
}
