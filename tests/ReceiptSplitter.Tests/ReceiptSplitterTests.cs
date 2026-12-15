using ReceiptSplitter.Core;

namespace ReceiptSplitter.Tests;

public class ReceiptParserTests
{
    [Fact]
    public void Parses_uk_receipt_keeping_service_and_dropping_included_vat()
    {
        const string text = """
            THE GREEN MAN
            Tel 01234 567890
            Table 12  Covers 3
            15/12/2026 19:42
            2 Pint Lager           £11.00
            Fish & Chips            16.50
            1 x Burger              14.5O
            Sticky Toffee Pudding    7.00
            Sub Total               49.00
            Service Charge 12.5%     6.13
            TOTAL                  £55.13
            VAT @ 20%                9.19
            Visa Debit             £55.13
            Change                   0.00
            """;

        var parsed = ReceiptParser.Parse(text);

        Assert.Equal("£", parsed.CurrencySymbol);
        Assert.Equal(
            [("Pint Lager", 2, 11.00m), ("Fish & Chips", 1, 16.50m), ("Burger", 1, 14.50m), ("Sticky Toffee Pudding", 1, 7.00m)],
            parsed.Items.Select(i => (i.Name, i.Quantity, i.Price)));
        Assert.Equal(49.00m, parsed.Subtotal);
        Assert.Equal(55.13m, parsed.Total);
        var adjustment = Assert.Single(parsed.Adjustments);
        Assert.Equal("Service Charge 12.5%", adjustment.Name);
        Assert.Equal(6.13m, adjustment.Value);
    }

    [Fact]
    public void Keeps_tax_when_it_is_needed_to_reach_the_total()
    {
        const string text = """
            Caesar Salad   $12.00
            Ribeye x2      $68.00
            Subtotal       $80.00
            Sales Tax       $7.10
            Total          $87.10
            """;

        var parsed = ReceiptParser.Parse(text);

        Assert.Equal("$", parsed.CurrencySymbol);
        Assert.Equal([("Caesar Salad", 1), ("Ribeye", 2)], parsed.Items.Select(i => (i.Name, i.Quantity)));
        var tax = Assert.Single(parsed.Adjustments);
        Assert.Equal(7.10m, tax.Value);
    }

    [Fact]
    public void Handles_comma_decimals_trailing_flags_and_discounts()
    {
        const string text = """
            Pizza Margherita   9,50 A
            Vino Rosso 1.250,00 €
            Happy hour discount 2,00-
            Total incl. VAT    1.257,50
            """;

        var parsed = ReceiptParser.Parse(text);

        Assert.Equal("€", parsed.CurrencySymbol);
        Assert.Equal([9.50m, 1250.00m], parsed.Items.Select(i => i.Price));
        var discount = Assert.Single(parsed.Adjustments);
        Assert.Equal(-2.00m, discount.Value);
        Assert.Equal(1257.50m, parsed.Total);
    }
}

public class BillCalculatorTests
{
    [Fact]
    public void Shared_items_are_split_and_pennies_allocated_so_totals_add_up()
    {
        var bill = new Bill();
        var (a, b, c) = (bill.AddPerson("Ann"), bill.AddPerson("Ben"), bill.AddPerson("Cat"));
        bill.Items.Add(new ReceiptItem { Name = "Nachos", Price = 10.00m, AssignedTo = [a.Id, b.Id, c.Id] });

        var summary = BillCalculator.Calculate(bill);

        Assert.Equal([3.34m, 3.33m, 3.33m], summary.Shares.Select(s => s.Total));
        Assert.Equal(0m, summary.UnassignedTotal);
    }

    [Fact]
    public void Proportional_extras_leave_the_share_of_unassigned_items_unassigned()
    {
        var bill = new Bill();
        var (a, b) = (bill.AddPerson("Ann"), bill.AddPerson("Ben"));
        bill.Items.Add(new ReceiptItem { Name = "Steak", Price = 30m, AssignedTo = [a.Id] });
        bill.Items.Add(new ReceiptItem { Name = "Salad", Price = 10m, AssignedTo = [b.Id] });
        bill.Items.Add(new ReceiptItem { Name = "Wine", Price = 20m });
        bill.Adjustments.Add(new Adjustment { Name = "Service", Kind = AdjustmentKind.Percentage, Value = 10m });
        bill.Adjustments.Add(new Adjustment { Name = "Cover", Value = 4m, Split = AdjustmentSplit.Equal });

        var summary = BillCalculator.Calculate(bill);

        Assert.Equal(70m, summary.GrandTotal);
        Assert.Equal([35m, 13m], summary.Shares.Select(s => s.Total));
        Assert.Equal(22m, summary.UnassignedTotal);
        Assert.Equal("Wine", Assert.Single(summary.UnassignedItems).Name);
    }

    [Fact]
    public void Everyone_except_the_payer_owes_the_payer()
    {
        var bill = new Bill();
        var (a, b) = (bill.AddPerson("Ann"), bill.AddPerson("Ben"));
        bill.Items.Add(new ReceiptItem { Name = "Pizza", Price = 12m, AssignedTo = [a.Id] });
        bill.Items.Add(new ReceiptItem { Name = "Pasta", Price = 11m, AssignedTo = [b.Id] });
        bill.PaidBy = a.Id;

        var settlement = Assert.Single(BillCalculator.Calculate(bill).Settlements);

        Assert.Equal((b, a, 11m), (settlement.From, settlement.To, settlement.Amount));
    }
}

public class BillTests
{
    [Fact]
    public void Splitting_an_item_into_units_preserves_the_total_and_position()
    {
        var bill = new Bill();
        bill.Items.Add(new ReceiptItem { Name = "Starter", Price = 5m });
        var drinks = new ReceiptItem { Name = "Lager", Quantity = 3, Price = 10m };
        bill.Items.Add(drinks);
        bill.Items.Add(new ReceiptItem { Name = "Main", Price = 9m });

        bill.SplitItemIntoUnits(drinks);

        Assert.Equal(["Starter", "Lager", "Lager", "Lager", "Main"], bill.Items.Select(i => i.Name));
        Assert.Equal([3.34m, 3.33m, 3.33m], bill.Items.Skip(1).Take(3).Select(i => i.Price));
    }

    [Fact]
    public void Split_unit_prices_keep_two_decimal_places_for_display()
    {
        var bill = new Bill();
        var lager = new ReceiptItem { Name = "Lager", Quantity = 2, Price = 11.00m };
        bill.Items.Add(lager);

        bill.SplitItemIntoUnits(lager);

        Assert.All(bill.Items, i => Assert.Equal("5.50", i.Price.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Removing_a_person_clears_their_assignments_and_payer_status()
    {
        var bill = new Bill();
        var ann = bill.AddPerson("Ann");
        var item = new ReceiptItem { Name = "Soup", Price = 6m, AssignedTo = [ann.Id] };
        bill.Items.Add(item);
        bill.PaidBy = ann.Id;

        bill.RemovePerson(ann.Id);

        Assert.Empty(item.AssignedTo);
        Assert.Null(bill.PaidBy);
    }
}
