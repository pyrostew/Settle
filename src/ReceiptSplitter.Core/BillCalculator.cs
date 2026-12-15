namespace ReceiptSplitter.Core;

public sealed record ShareLine(string Description, decimal Amount, bool IsAdjustment);

public sealed record PersonShare(
    Person Person,
    decimal ItemsSubtotal,
    decimal AdjustmentsTotal,
    decimal Total,
    IReadOnlyList<ShareLine> Lines);

public sealed record Settlement(Person From, Person To, decimal Amount);

public sealed record BillSummary(
    decimal ItemsTotal,
    decimal AdjustmentsTotal,
    decimal GrandTotal,
    decimal UnassignedTotal,
    IReadOnlyList<ReceiptItem> UnassignedItems,
    IReadOnlyList<PersonShare> Shares,
    IReadOnlyList<Settlement> Settlements);

public static class BillCalculator
{
    public static BillSummary Calculate(Bill bill)
    {
        var people = bill.People;
        var personIds = people.Select(p => p.Id).ToHashSet();
        var itemsTotal = bill.Items.Sum(i => i.Price);

        var itemShares = people.ToDictionary(p => p.Id, _ => 0m);
        var adjustmentShares = people.ToDictionary(p => p.Id, _ => 0m);
        var lines = people.ToDictionary(p => p.Id, _ => new List<ShareLine>());
        var unassignedItems = new List<ReceiptItem>();

        foreach (var item in bill.Items)
        {
            var assignees = item.AssignedTo.Where(personIds.Contains).Distinct().ToList();
            if (assignees.Count == 0)
            {
                if (item.Price != 0)
                {
                    unassignedItems.Add(item);
                }

                continue;
            }

            var share = item.Price / assignees.Count;
            var description = assignees.Count == 1 ? item.Name : $"{item.Name} (shared {assignees.Count} ways)";
            foreach (var id in assignees)
            {
                itemShares[id] += share;
                lines[id].Add(new ShareLine(description, share, IsAdjustment: false));
            }
        }

        var adjustmentsTotal = 0m;
        foreach (var adjustment in bill.Adjustments)
        {
            var amount = adjustment.ResolveAmount(itemsTotal);
            adjustmentsTotal += amount;
            if (amount == 0 || people.Count == 0)
            {
                continue;
            }

            foreach (var person in people)
            {
                // Proportional shares are relative to the whole bill, so the portion attributable to
                // unassigned items stays unassigned until those items are given to someone.
                var portion = adjustment.Split == AdjustmentSplit.Equal || itemsTotal == 0
                    ? amount / people.Count
                    : amount * itemShares[person.Id] / itemsTotal;

                if (portion == 0)
                {
                    continue;
                }

                adjustmentShares[person.Id] += portion;
                lines[person.Id].Add(new ShareLine(adjustment.Name, portion, IsAdjustment: true));
            }
        }

        var grandTotal = itemsTotal + adjustmentsTotal;
        var exactTotals = people.Select(p => itemShares[p.Id] + adjustmentShares[p.Id]).ToList();
        var exactUnassigned = grandTotal - exactTotals.Sum();
        var roundedTotals = Money.RoundPreservingTotal([.. exactTotals, exactUnassigned]);

        var shares = people
            .Select((person, i) => new PersonShare(
                person,
                Round(itemShares[person.Id]),
                Round(adjustmentShares[person.Id]),
                roundedTotals[i],
                lines[person.Id]))
            .ToList();

        var payer = people.FirstOrDefault(p => p.Id == bill.PaidBy);
        var settlements = payer is null
            ? []
            : shares
                .Where(s => s.Person.Id != payer.Id && s.Total > 0)
                .Select(s => new Settlement(s.Person, payer, s.Total))
                .ToList();

        return new BillSummary(
            itemsTotal,
            adjustmentsTotal,
            grandTotal,
            roundedTotals[^1],
            unassignedItems,
            shares,
            settlements);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
