namespace ReceiptSplitter.Core;

public sealed class Person
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int ColorIndex { get; set; }
}

public sealed class ReceiptItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int Quantity { get; set; } = 1;

    /// <summary>Line total for this item (not the unit price).</summary>
    public decimal Price { get; set; }

    /// <summary>People sharing this item. The price is split equally between them.</summary>
    public List<Guid> AssignedTo { get; set; } = [];
}

public enum AdjustmentKind
{
    FixedAmount,
    Percentage,
}

public enum AdjustmentSplit
{
    /// <summary>Shared in proportion to what each person ordered.</summary>
    Proportional,

    /// <summary>Shared equally between everyone on the bill.</summary>
    Equal,
}

/// <summary>An extra charge (service, tip, tax) or a discount (negative value) applied to the whole bill.</summary>
public sealed class Adjustment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public AdjustmentKind Kind { get; set; } = AdjustmentKind.FixedAmount;

    /// <summary>A currency amount, or a percentage of the items total when <see cref="Kind"/> is Percentage.</summary>
    public decimal Value { get; set; }

    public AdjustmentSplit Split { get; set; } = AdjustmentSplit.Proportional;

    public decimal ResolveAmount(decimal itemsTotal) => Kind == AdjustmentKind.Percentage
        ? Math.Round(itemsTotal * Value / 100m, 2, MidpointRounding.AwayFromZero)
        : Value;
}

public sealed class Bill
{
    public string CurrencySymbol { get; set; } = "£";
    public List<Person> People { get; set; } = [];
    public List<ReceiptItem> Items { get; set; } = [];
    public List<Adjustment> Adjustments { get; set; } = [];
    public Guid? PaidBy { get; set; }

    /// <summary>The total printed on the receipt, used to sanity-check the items.</summary>
    public decimal? ReceiptTotal { get; set; }

    public string? OcrText { get; set; }

    public Person AddPerson(string name)
    {
        var usedColors = People.Select(p => p.ColorIndex).ToHashSet();
        var color = 0;
        while (usedColors.Contains(color))
        {
            color++;
        }

        var person = new Person { Name = name.Trim(), ColorIndex = color };
        People.Add(person);
        return person;
    }

    public void RemovePerson(Guid personId)
    {
        People.RemoveAll(p => p.Id == personId);
        foreach (var item in Items)
        {
            item.AssignedTo.Remove(personId);
        }

        if (PaidBy == personId)
        {
            PaidBy = null;
        }
    }

    public void ToggleAssignment(ReceiptItem item, Guid personId)
    {
        if (!item.AssignedTo.Remove(personId))
        {
            item.AssignedTo.Add(personId);
        }
    }

    /// <summary>
    /// Replaces an item with a quantity greater than one (e.g. "3 Lager") with that many single items
    /// so each can be assigned to a different person. Pennies are distributed so the total is unchanged.
    /// </summary>
    public void SplitItemIntoUnits(ReceiptItem item)
    {
        var index = Items.IndexOf(item);
        if (index < 0 || item.Quantity <= 1)
        {
            return;
        }

        var unitPrices = Money.RoundPreservingTotal(Enumerable.Repeat(item.Price / item.Quantity, item.Quantity).ToList());
        var units = unitPrices.Select(price => new ReceiptItem { Name = item.Name, Quantity = 1, Price = price });
        Items.RemoveAt(index);
        Items.InsertRange(index, units);
    }

    public void ApplyParsedReceipt(ParsedReceipt parsed, bool replaceExisting)
    {
        if (replaceExisting)
        {
            Items.Clear();
            Adjustments.Clear();
            ReceiptTotal = parsed.Total;
        }
        else if (parsed.Total is decimal total)
        {
            ReceiptTotal = (ReceiptTotal ?? 0m) + total;
        }

        Items.AddRange(parsed.Items);
        Adjustments.AddRange(parsed.Adjustments);

        if (parsed.CurrencySymbol is not null)
        {
            CurrencySymbol = parsed.CurrencySymbol;
        }
    }
}
