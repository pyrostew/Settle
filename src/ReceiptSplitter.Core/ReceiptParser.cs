using System.Globalization;
using System.Text.RegularExpressions;

namespace ReceiptSplitter.Core;

public sealed class ParsedReceipt
{
    public List<ReceiptItem> Items { get; } = [];
    public List<Adjustment> Adjustments { get; } = [];
    public decimal? Subtotal { get; set; }
    public decimal? Total { get; set; }
    public string? CurrencySymbol { get; set; }

    /// <summary>Lines that were not recognised as items, extras or totals.</summary>
    public List<string> IgnoredLines { get; } = [];
}

/// <summary>Best-effort extraction of line items from OCR text of a restaurant receipt.</summary>
public static partial class ReceiptParser
{
    private enum LineKind { Item, Ignore, Subtotal, Total, Tax, Service, Discount }

    private const int MaxReconcileCandidates = 10;

    public static ParsedReceipt Parse(string? text)
    {
        var result = new ParsedReceipt();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        result.CurrencySymbol = DetectCurrency(text);
        var candidates = new List<(Adjustment Adjustment, bool IsTax)>();
        var totals = new List<decimal>();

        foreach (var rawLine in text.Split('\n'))
        {
            var line = NormalizeLine(rawLine);
            if (line.Length == 0)
            {
                continue;
            }

            var match = PriceLineRegex().Match(line);
            if (!match.Success || !TryParseAmount(match.Groups["price"].Value, out var amount))
            {
                result.IgnoredLines.Add(line);
                continue;
            }

            if (match.Groups["neg"].Success || match.Groups["trailneg"].Success)
            {
                amount = -amount;
            }

            var body = match.Groups["body"].Value.Trim();
            switch (Classify(body))
            {
                case LineKind.Subtotal:
                    result.Subtotal = amount;
                    break;
                case LineKind.Total:
                    totals.Add(amount);
                    break;
                case LineKind.Tax:
                    candidates.Add((NewAdjustment(body, amount, "Tax"), IsTax: true));
                    break;
                case LineKind.Service:
                    candidates.Add((NewAdjustment(body, amount, "Service charge"), IsTax: false));
                    break;
                case LineKind.Discount:
                    candidates.Add((NewAdjustment(body, -Math.Abs(amount), "Discount"), IsTax: false));
                    break;
                case LineKind.Item when TryCreateItem(body, amount, out var item):
                    result.Items.Add(item);
                    break;
                default:
                    result.IgnoredLines.Add(line);
                    break;
            }
        }

        if (totals.Count > 0)
        {
            result.Total = totals.Max();
        }

        result.Adjustments.AddRange(ChooseAdjustments(result, candidates));
        return result;
    }

    /// <summary>
    /// Tax lines are often informational (e.g. VAT included in prices) while service charges are usually
    /// added on top. When the receipt total is known, pick the combination of extras that makes the items
    /// add up to it, preferring service charges/discounts over tax. Otherwise keep everything for review.
    /// </summary>
    private static IEnumerable<Adjustment> ChooseAdjustments(
        ParsedReceipt result,
        List<(Adjustment Adjustment, bool IsTax)> candidates)
    {
        if (result.Total is not decimal total || candidates.Count is 0 or > MaxReconcileCandidates)
        {
            return candidates.Select(c => c.Adjustment);
        }

        var itemsTotal = result.Items.Sum(i => i.Price);
        int? bestMask = null;
        var bestScore = (NonTax: -1, All: -1);

        for (var mask = 0; mask < 1 << candidates.Count; mask++)
        {
            var sum = itemsTotal;
            var score = (NonTax: 0, All: 0);
            for (var i = 0; i < candidates.Count; i++)
            {
                if ((mask & (1 << i)) == 0)
                {
                    continue;
                }

                sum += candidates[i].Adjustment.Value;
                score.All++;
                if (!candidates[i].IsTax)
                {
                    score.NonTax++;
                }
            }

            if (sum == total && score.CompareTo(bestScore) > 0)
            {
                bestMask = mask;
                bestScore = score;
            }
        }

        return bestMask is int chosen
            ? candidates.Where((_, i) => (chosen & (1 << i)) != 0).Select(c => c.Adjustment)
            : candidates.Select(c => c.Adjustment);
    }

    private static LineKind Classify(string body)
    {
        if (IgnoreRegex().IsMatch(body) || DateRegex().IsMatch(body))
        {
            return LineKind.Ignore;
        }

        if (SubtotalRegex().IsMatch(body))
        {
            return LineKind.Subtotal;
        }

        var isTotal = TotalRegex().IsMatch(body);
        var mentionsIncluded = IncludedRegex().IsMatch(body);
        if (isTotal && mentionsIncluded)
        {
            return LineKind.Total;
        }

        if (TaxRegex().IsMatch(body))
        {
            return mentionsIncluded ? LineKind.Ignore : LineKind.Tax;
        }

        if (ServiceRegex().IsMatch(body))
        {
            return LineKind.Service;
        }

        if (DiscountRegex().IsMatch(body))
        {
            return LineKind.Discount;
        }

        return isTotal ? LineKind.Total : LineKind.Item;
    }

    private static bool TryCreateItem(string body, decimal amount, out ReceiptItem item)
    {
        var quantity = 1;
        var name = body;

        var leading = LeadingQuantityRegex().Match(name);
        if (leading.Success && int.TryParse(leading.Groups["qty"].Value, out var q) && q is > 0 and <= 50)
        {
            quantity = q;
            name = name[leading.Length..];
        }
        else
        {
            var trailing = TrailingQuantityRegex().Match(name);
            if (trailing.Success && int.TryParse(trailing.Groups["qty"].Value, out q) && q is > 0 and <= 50)
            {
                quantity = q;
                name = name[..trailing.Index];
            }
        }

        name = CleanName(name);
        item = new ReceiptItem { Name = name, Quantity = quantity, Price = amount };
        return amount != 0 && name.Count(char.IsLetter) >= 2;
    }

    private static Adjustment NewAdjustment(string body, decimal amount, string fallbackName)
    {
        var name = CleanName(body);
        return new Adjustment
        {
            Name = name.Count(char.IsLetter) >= 2 ? name : fallbackName,
            Kind = AdjustmentKind.FixedAmount,
            Value = amount,
        };
    }

    private static string CleanName(string name)
    {
        name = TrailingPricesRegex().Replace(name, "");
        name = MultiSpaceRegex().Replace(name, " ");
        return name.Trim(' ', '.', ':', '-', '*', '#', '@', ',');
    }

    private static string NormalizeLine(string rawLine)
    {
        var line = rawLine.Replace('\t', ' ').Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-');
        line = MultiSpaceRegex().Replace(line, " ").Trim();

        // OCR frequently inserts a space after the decimal point: "12. 50" -> "12.50".
        line = SplitDecimalRegex().Replace(line, "$1$2$3");

        // Fix common letter/digit confusion, but only in the final token where the price lives.
        var lastSpace = line.LastIndexOf(' ');
        var lastToken = line[(lastSpace + 1)..];
        if (OcrPriceTokenRegex().IsMatch(lastToken) && lastToken.Any(char.IsDigit))
        {
            var fixedToken = lastToken.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1');
            line = line[..(lastSpace + 1)] + fixedToken;
        }

        return line;
    }

    private static bool TryParseAmount(string token, out decimal amount)
    {
        // The last separator is the decimal point; any others are thousands separators.
        var lastSeparator = token.LastIndexOfAny(['.', ',']);
        var integerPart = token[..lastSeparator].Replace(".", "").Replace(",", "");
        var normalized = $"{integerPart}.{token[(lastSeparator + 1)..]}";
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static string? DetectCurrency(string text)
    {
        var counts = new Dictionary<string, int>
        {
            ["£"] = text.Count(c => c == '£') + GbpRegex().Count(text),
            ["$"] = text.Count(c => c == '$') + UsdRegex().Count(text),
            ["€"] = text.Count(c => c == '€') + EurRegex().Count(text),
        };

        var best = counts.MaxBy(kv => kv.Value);
        return best.Value > 0 ? best.Key : null;
    }

    [GeneratedRegex(@"^(?<body>.*?)\s*(?<cur>[£$€])?\s*(?<neg>-)?(?<price>\d{1,3}(?:[.,]\d{3})+[.,]\d{2}|\d+[.,]\d{2})(?<trailneg>-)?(?:\s*[A-Za-z*#£$€]{1,3})?$")]
    private static partial Regex PriceLineRegex();

    [GeneratedRegex(@"\b(cash|change|card|visa|master\s*card|amex|maestro|debit|credit|tender(ed)?|payment|paid|auth(orisation|orization)?|contactless|net|rounding|vat\s*(no|reg|number)|tel|phone)\b", RegexOptions.IgnoreCase)]
    private static partial Regex IgnoreRegex();

    [GeneratedRegex(@"\b\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4}\b")]
    private static partial Regex DateRegex();

    [GeneratedRegex(@"sub\s*-?\s*total|\bex(cl?)?\.?\s*(vat|tax)\b|\bbefore\s+tax\b", RegexOptions.IgnoreCase)]
    private static partial Regex SubtotalRegex();

    [GeneratedRegex(@"\btotal\b|\bamount\s+due\b|\bbalance\b|\bto\s+pay\b|\bdue\b", RegexOptions.IgnoreCase)]
    private static partial Regex TotalRegex();

    [GeneratedRegex(@"\binc(l|luded|luding)?\b\.?", RegexOptions.IgnoreCase)]
    private static partial Regex IncludedRegex();

    [GeneratedRegex(@"\b(vat|tax|gst|hst|pst)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TaxRegex();

    [GeneratedRegex(@"service|\bserv\.?\s*ch|\bs/c\b|gratuity|\btips?\b|optional\s+charge", RegexOptions.IgnoreCase)]
    private static partial Regex ServiceRegex();

    [GeneratedRegex(@"discount|\bdisc\b|promo|voucher|coupon|\boff\b|\boffer\b|reward|comp(limentary)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex DiscountRegex();

    [GeneratedRegex(@"^(?<qty>\d{1,2})(?:\s*[xX*]\s*|\s+)(?=[^\d\s])")]
    private static partial Regex LeadingQuantityRegex();

    [GeneratedRegex(@"\s+[xX]\s?(?<qty>\d{1,2})$")]
    private static partial Regex TrailingQuantityRegex();

    [GeneratedRegex(@"(\s*[@xX]?\s*[£$€]?\d+[.,]\d{2})+\s*$")]
    private static partial Regex TrailingPricesRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"(\d)([.,])\s(\d{2})(?!\d)")]
    private static partial Regex SplitDecimalRegex();

    [GeneratedRegex(@"^[£$€-]?[\dOoIl]+[.,][\dOoIl]{2}-?$")]
    private static partial Regex OcrPriceTokenRegex();

    [GeneratedRegex(@"\bGBP\b")]
    private static partial Regex GbpRegex();

    [GeneratedRegex(@"\bUSD\b")]
    private static partial Regex UsdRegex();

    [GeneratedRegex(@"\bEUR\b")]
    private static partial Regex EurRegex();
}
