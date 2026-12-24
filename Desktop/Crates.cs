using System.Text.RegularExpressions;

namespace GoblinGPT;

sealed partial class Ledger
{
    record Material(int Id, int Count, string Name);
    record Purchase(long Cost, Stack? Offer, Purchase? Previous);
    static readonly Dictionary<int, Material[]> Crates = ReadCrates();

    static Dictionary<int, Material[]> ReadCrates()
    {
        // Share Crationeer's literal data table with the game without executing Lua.
        using var file = typeof(Ledger).Assembly.GetManifestResourceStream("Bundles.lua")!;
        using var reader = new StreamReader(file);
        var catalog = new Dictionary<int, Material[]>();
        var entry = new Regex(@"^\s*\[(\d+)\]\s*=");
        var material = new Regex(@"\{\s*(\d+),\s*(\d+),\s*""([^""]+)""\s*\}");
        while (reader.ReadLine() is string line)
        {
            var key = entry.Match(line);
            if (!key.Success) continue;
            var rows = material.Matches(line).Select(m => new Material(
                int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Value)).ToArray();
            if (rows.Length == 0 || rows.Length != line.Count(c => c == '{') - 1)
                throw new InvalidDataException("Invalid crate requirements.");
            catalog.Add(int.Parse(key.Groups[1].Value), rows);
        }
        return catalog;
    }

    // Count surplus toward the target, but pay for the entire stack.
    static Purchase? Cover(int need, IEnumerable<KeyValuePair<Stack,int>> offers)
    {
        var best = new Purchase?[need + 1];
        best[0] = new(0, null, null);
        foreach (var (offer, available) in offers.OrderBy(p => p.Key.Cost))
        {
            if (best[need] is Purchase complete && complete.Cost <= offer.Cost) break;
            int limit = Math.Min(available, 1 + (need - 1) / offer.Size);
            for (int copy = 0; copy < limit; copy++)
                for (int have = need - 1; have >= 0; have--)
                {
                    if (best[have] is not Purchase previous) continue;
                    int next = have + Math.Min(need - have, offer.Size);
                    long cost = previous.Cost + offer.Cost;
                    if (best[next] == null || cost < best[next]!.Cost)
                        best[next] = new(cost, offer, previous);
                }
        }
        return best[need];
    }

    static string ShoppingList(Purchase plan)
    {
        List<Stack> purchases = [];
        for (var p = plan; p?.Offer != null; p = p.Previous) purchases.Add(p.Offer);
        return string.Join(", ", purchases.GroupBy(b => b).Select(g =>
            $"{g.Count()} × stack of {g.Key.Size} at {Money(g.Key.Cost)} per stack"));
    }

    string CrateReport(string filter)
    {
        long Owned(int id) => Bags.GetValueOrDefault(id) + bound.GetValueOrDefault(id);
        var materials = Crates.Values.SelectMany(rows => rows).Select(m => m.Id).ToHashSet();
        var offers = stacks.Where(p => materials.Contains(p.Key.Item)).ToLookup(p => p.Key.Item);
        List<(long Held, long? Cost, string Text)> reports = [];
        foreach (var (id, requirements) in Crates)
        {
            string name = names.GetValueOrDefault(id, "Waylaid Crate");
            if (filter != id.ToString() && !name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !requirements.Any(m => m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || m.Id.ToString() == filter)) continue;
            long? total = 0;
            List<string> lines = [];
            foreach (var row in requirements)
            {
                long have = Owned(row.Id);
                int missing = (int)Math.Max(0, row.Count - have);
                string detail = "Ready";
                if (missing > 0)
                {
                    var plan = Cover(missing, offers[row.Id]);
                    total += plan?.Cost;
                    detail = $"Need {missing} · " + (plan == null ? (scan == 0 ? "Scan AH" : "Insufficient listings") : ShoppingList(plan));
                }
                lines.Add($"{row.Name} {have}/{row.Count} · {detail}");
            }
            string cost = total switch
            {
                null => "Cost unknown",
                0 => "Materials ready",
                _ => $"Spend {Money(total.Value)}" + (total > Gold ? " (over budget)" : "")
            };
            reports.Add((Owned(id), total, $"{name} #{id} · {Owned(id)} held · {cost}\n" + string.Join("\n", lines)));
        }
        if (reports.Count == 0) return "No supported crate matches that search.";
        var ordered = reports.OrderByDescending(r => r.Held > 0).ThenBy(r => r.Cost ?? long.MaxValue);
        return $"{Age} · {reports.Count} crate type{(reports.Count == 1 ? "" : "s")} · Held first, then lowest spend\n" +
            "Each estimate fills one crate independently using bags and whole auction stacks. Crate purchase excluded.\n\n" +
            string.Join("\n\n", ordered.Select(r => r.Text));
    }
}
