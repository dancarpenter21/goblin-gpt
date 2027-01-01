namespace GoblinGPT;

sealed partial class Store
{
    internal record Entry(long At, string Kind, int Item, long Qty, long Copper, string Detail, long Seq=0);
    internal List<Entry> Entries(string source)
    {
        using var q = Command("SELECT at,kind,item,qty,copper,detail,seq FROM events WHERE source=$0 AND at>=$1 ORDER BY at DESC,seq DESC", FileSource(source), Cutoff);
        using var r = q.ExecuteReader();
        List<Entry> rows = [];
        while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt64(3), r.GetInt64(4), r.GetString(5), r.GetInt64(6)));
        return rows;
    }
    internal bool Gaps(string source)
    {
        using var q = Command("""
            SELECT coalesce(max(seq)-min(seq)+1>count(distinct seq),0) FROM scans
            WHERE source IN ($0,$0||'|Faction',$0||'|Neutral') AND seq>0 AND at>=$1
            """, FileSource(source), Cutoff);
        return (long)q.ExecuteScalar()! != 0;
    }
    internal Dictionary<int, List<Point>> Prices(string source, bool unit, long since)
    {
        using var q = Command("""
            SELECT o.item,s.at,min(CASE WHEN $1 THEN buy ELSE buy/size END),sum(size*n)
            FROM scans s CROSS JOIN offers o ON o.scan=s.id WHERE s.source=$0 AND s.at>=$2
            GROUP BY s.id,o.item ORDER BY s.at,s.seq
            """, source, unit, Math.Max(Cutoff, since));
        using var r = q.ExecuteReader();
        Dictionary<int, List<Point>> rows = [];
        while (r.Read())
        {
            int id = r.GetInt32(0);
            if (!rows.TryGetValue(id, out var list)) rows[id] = list = [];
            list.Add(new(r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)));
        }
        return rows;
    }
}

sealed partial class Ledger
{
    internal Func<string, string, int, long, string>? Analyze { get; init; }
    internal long ScanTime => scan;
    internal int Resolve(string term) => term.Length==0 ? 0 : int.TryParse(term, out int id) ? id :
        names.FirstOrDefault(x => x.Value.Equals(term, StringComparison.OrdinalIgnoreCase)).Key;
    internal record Signal(int Item, long Fair, long Ceiling, long Quantity, long Spend, long Gain, int Risk, bool Quick, string Text);
    static long Median(IEnumerable<long> values)
    {
        var a = values.Order().ToArray();
        return a.Length == 0 ? 0 : a[(a.Length - 1) / 2] + (a[a.Length / 2] - a[(a.Length - 1) / 2]) / 2;
    }
    static string Price(long n) => n <= 0 ? "unknown" : Money(n);
    static string Signed(long n) => (n < 0 ? "−" : "+") + Money(Math.Abs(n));
    internal Signal Value(int id, List<Store.Point> history, IEnumerable<Store.Entry> sales, long patch = 0,
        IEnumerable<KeyValuePair<Stack, int>>? depth = null)
    {
        var points = history.Where(p => p.At >= Math.Max(Store.Cutoff, patch) && p.At <= scan)
            .GroupBy(p => p.At / 3600).Select(g => new Store.Point(g.Last().At, Median(g.Select(p => p.Ask)), Median(g.Select(p => p.Quantity)))).ToArray();
        var receipts = sales.Where(s => s.At >= Math.Max(Store.Cutoff, patch) && s.Qty > 0 && s.Kind == "sale").ToArray();
        long sold = receipts.Sum(x => x.Qty);
        long personal = sold == 0 ? 0 : receipts.Sum(x => x.Copper) / sold;
        long Window(int days) => Median(points.Where(x => x.At >= scan - days * 86400).Select(p => p.Ask));
        long day = Window(1), week = Window(7), month = Window(30), typical = Median(points.Select(x => x.Ask));
        long supply = Median(points.Select(x => x.Quantity)), available = history.LastOrDefault(x => x.At == scan)?.Quantity ?? 0;
        long mad = Median(points.Select(x => Math.Abs(x.Ask - typical)));
        int days = points.Select(p => p.At / 86400).Distinct().Count();
        long observedSpan = points.Length == 0 ? 0 : points[^1].At - points[0].At;
        int drops = points.Zip(points.Skip(1)).Count(x => x.Second.Quantity < x.First.Quantity);
        bool glut = available > supply * 2, falling = day < week * .85m, volatilePrice = mad > typical * .2m;
        int shortWeight = glut || falling || volatilePrice ? 6 : 3;
        long fair = days < 2 || observedSpan < 86400 || day == 0 ? 0 : (day * shortWeight + week * 2 + month) / (shortWeight + 3);
        if (personal > 0 && fair > 0) fair = (fair * 2 + personal * 100 / (100 - fee)) / 3;
        var sample=Results(id);
        long ceiling = sample.NoSales ? 0 : Math.Max(0, Proceeds(id,fair) - 1);
        long qty = 0, cost = 0;
        bool quoted = shortDeposits.TryGetValue(id,out var upfront);
        var offers = depth ?? stacks.Where(x => x.Key.Item == id);
        foreach (var (s, n) in offers.Where(x => x.Key.Cost <= ceiling*x.Key.Size)
                     .OrderBy(x => (decimal)x.Key.Cost/x.Key.Size).ThenBy(x => x.Key.Size))
        {
            long count = Math.Min(n,(Gold-cost-upfront*qty)/(s.Cost+upfront*s.Size));
            qty += s.Size*count;
            cost += s.Cost*count;
        }
        long gain = qty * (ceiling + 1) - cost;
        int rebounds = 0, dips = 0;
        long? low = null;
        foreach (var p in points)
        {
            if (fair == 0) break;
            if (low.HasValue && p.At - low > 3 * 86400) low = null;
            if (low.HasValue && p.Ask >= fair) { rebounds++; low = null; }
            if (low == null && p.Ask < fair * .85m) { low = p.At; dips++; }
        }
        bool quick = !sample.NoSales && (sample.Records<5 || sample.Sold>sample.Expired) && available > 0 && fair > 0 && Now - scan < 3600 && days >= 3 && !falling && !glut && (rebounds >= 2 || receipts.Any(x => x.At >= Now - 3 * 86400 && x.At<=Now));
        int risk = Now - scan >= 3600 || days < 3 || glut || falling || volatilePrice || sold == 0 ? 2 : quick && receipts.Length >= 3 ? 0 : 1;
        string confidence = days < 3 ? "low" : days >= 7 && receipts.Length >= 3 ? "higher" : "limited";
        string text = $"{Label(id)} #{id} · {Age} · ask {Price(price.GetValueOrDefault(id))} · fair {Price(fair)} · {confidence} confidence\n" +
            $"Median asks 24h {Price(day)}, 7d {Price(week)}, 30d {Price(month)}, retained {Price(typical)}. {points.Length} hourly samples over {days} days. Median absolute deviation {Money(mad)}.\n" +
            $"Supply {available} vs typical {supply}. {drops} observed decreases (not sales). {Exposure(id)} {rebounds}/{dips} observed dips recovered in 3d (open dips included).\n" +
            $"Risk {new[] { "lower", "medium", "high" }[risk]}. {(quick ? "Short-term candidate" : "Time to sell unknown")}. Recent weight {shortWeight}, week 2, month 1. {(personal > 0 ? "Sales contribute 1/3." : "No house-specific receipt prices.")} " +
            (fair == 0 ? "Need observations on multiple days." : $"Ceiling {Price(ceiling)} each. {qty} units in qualifying whole stacks for {Money(cost)}. Estimated gain {Money(gain)} if all resell at fair value after {fee}% cut, including modeled losses where available.");
        if (qty>0 && quoted)
        {
            long firstSale = qty * (fair*(100-fee)/100) - cost;
            text += $" Cash to buy and post singles {Money(cost+qty*upfront)}. Gain if each expires once then sells {Signed(firstSale-qty*upfront)}.";
        }
        if (patch > 0) text += $"\nPost-change only since {DateTimeOffset.FromUnixTimeSeconds(patch):yyyy-MM-dd}. Earlier median {Price(Median(history.Where(x => x.At < patch).Select(x => x.Ask)))}.";
        return new(id, fair, ceiling, qty, cost, gain, risk, quick, text);
    }

    // Price the observed recipe using only offers already seen at craft time.
    string CraftEvidence(Store db, string source, bool unit, Store.Entry craft, List<Store.Entry> events)
    {
        var recipe = craft.Detail.Split(',');
        if (recipe.Length < 6 || recipe[0] != "R") return "";
        var items = new List<string>();
        long cost = 0;
        bool known = true;
        for (int i = 4; i + 1 < recipe.Length; i += 2)
        {
            int ingredient = int.Parse(recipe[i]), count = int.Parse(recipe[i + 1]);
            var ask = db.Series(source, ingredient, unit).LastOrDefault(p => p.At <= craft.At);
            items.Add($"{count} × {Label(ingredient)} at {Price(ask?.Ask ?? 0)}");
            if (ask == null) known = false;
            else cost += ask.Ask * count;
        }
        var output = db.Series(source, craft.Item, unit).LastOrDefault(p => p.At <= craft.At);
        string margin = known && output != null ? Signed(output.Ask * craft.Qty * (100 - fee) / 100 - cost) : "unknown";
        var sold = events.Where(x => x.Kind == "sale" && x.Item == craft.Item && x.At >= craft.At).Sum(x => x.Qty);
        return $" Recipe minimum yield. Standard inputs {string.Join(", ", items)}. Estimated margin at last asks {margin}. Later invoice units of same item: {sold} (cannot prove batch).";
    }

    // Purchase lots are a cost convention, not item provenance. Do not silently
    // assign zero cost to older inventory, crafted items or partial receipts.
    internal static string MatchedSales(IEnumerable<Store.Entry> rows)
    {
        decimal profit = 0;
        long matched = 0, unknown = 0;
        foreach (var group in rows.Where(x => x.Kind is "sale" or "purchase").GroupBy(x => x.Item))
        {
            LinkedList<(long Qty, decimal Cost)> lots = [];
            foreach (var x in group.Reverse())
            {
                if (x.Qty <= 0) continue;
                if (x.Kind == "purchase")
                {
                    if (group.Key > 0) lots.AddLast((x.Qty, -(decimal)x.Copper / x.Qty));
                    continue;
                }
                long left = x.Qty;
                while (left > 0 && lots.First is { } head)
                {
                    var lot = head.Value;
                    long n = Math.Min(left, lot.Qty);
                    profit += n * ((decimal)x.Copper / x.Qty - lot.Cost);
                    matched += n;
                    left -= n;
                    if (n == lot.Qty) lots.RemoveFirst();
                    else head.Value = (lot.Qty - n, lot.Cost);
                }
                unknown += left;
            }
        }
        return $"Invoice FIFO estimate on {matched} matched units: {(matched > 0 ? Signed((long)profit) : "unknown")}. {unknown} sold units without matching purchase. Excludes lost deposits and other uses.";
    }

    internal string Analytics(Store db, string source, bool unit, string action, string term, int offset, long patch = 0)
    {
        int id = Resolve(term);
        var events = db.Entries(source);
        if (action=="experiments" || action=="auctions" && (term=="" || id>0))
            return Auctions(events,action=="experiments"?0:id,offset,action=="experiments"?term:null,db.Tests(source),
                (house,item,at)=>db.Series(Store.FileSource(source)+"|"+house,item,unit).LastOrDefault(p=>p.At<=at));
        string warning = (db.Gaps(source) ? "Missing scan batches. " : "") + (scan == 0 ? "No current scan. " : Age + " · ");
        if (term != "" && id == 0 && action != "events") return "Specify exact item name or ID. Matches: " +
            string.Join(", ", names.Where(x => x.Value.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(12).Select(x => $"{x.Value} #{x.Key}"));
        if (action == "sellthrough") return SellThrough(id,offset);
        if (action == "arbitrage") return Arbitrage(db,source,unit,id,offset);
        if (action == "events")
        {
            var rows = events.Where(e => id != 0 ? e.Item == id : term == "" || e.Kind.Contains(term, StringComparison.OrdinalIgnoreCase) || e.Detail.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            return "Character-wide activity across houses. " + MatchedSales(rows) + $" Observed records {rows.Length}. Net invoice proceeds less purchases {Signed(rows.Where(x => x.Kind is "sale" or "purchase").Sum(x => x.Copper))}. " +
                $"Gold changes {Signed(rows.Where(x => x.Kind == "gold").Sum(x => x.Copper))}. Separate views, never add them. Bag and gold context is inferred. Loot seen is not proof of gathering.\n" +
                string.Join("\n", rows.Skip(offset).Take(40).Select(e => $"{DateTimeOffset.FromUnixTimeSeconds(e.At).LocalDateTime:g} {e.Kind} {(e.Item == 0 ? "" : Label(e.Item))} ×{e.Qty} {Signed(e.Copper)} {e.Detail}" + (e.Kind == "recipe" ? CraftEvidence(db, source, unit, e, events) : "")));
        }
        if (action == "recipes")
        {
            var cache = new Dictionary<int, Dictionary<long, long>>();
            Dictionary<long, long> ByScan(int item)
            {
                if (!cache.ContainsKey(item)) cache[item] = db.Series(source, item, unit).GroupBy(p => p.At).ToDictionary(g => g.Key, g => g.Last().Ask);
                return cache[item];
            }
            return "Historical margins at lowest asks, before stack rounding. Uses recorded formula at scan time, current formula where history is missing. Unknown if no common scans.\n" +
                string.Join("\n", recipes.Where(r => id == 0 || r.Output == id || r.Needs.ContainsKey(id)).Skip(offset).Take(30).Select(r =>
                {
                    var versions = events.Where(e => e.Kind == "formula" && e.Detail.StartsWith($"R,{r.Id},"))
                        .Select(e =>
                        {
                            var row = e.Detail.Split(',').Select(x => int.TryParse(x, out int n) ? n : 0).ToArray();
                            Dictionary<int, int> needs = [];
                            for (int i = 4; i + 1 < row.Length; i += 2) needs[row[i]] = needs.GetValueOrDefault(row[i]) + row[i + 1];
                            return (e.At, Formula: new Recipe(row[2], row[3], needs, r.Id));
                        }).ToList();
                    var margins = ByScan(r.Output).Select(x =>
                    {
                        var formula = versions.FirstOrDefault(v => v.At <= x.Key).Formula ?? r;
                        if (formula.Output != r.Output || !formula.Needs.Keys.All(k => ByScan(k).ContainsKey(x.Key))) return (long?)null;
                        return x.Value * formula.Yield * (100 - fee) / 100 - formula.Needs.Sum(k => ByScan(k.Key)[x.Key] * k.Value);
                    }).OfType<long>().ToArray();
                    return Label(r.Output) + (margins.Length == 0 ? " unknown" : $" median {Signed(Median(margins))}, latest {Signed(margins.Last())}, profitable {margins.Count(m => m > 0)}/{margins.Length}") + $" [{CooldownInfo(r.Id)}]";
                }));
        }
        // Keep formula events for historical margins, but never blend untagged receipt prices into a tagged market.
        if (Store.House(source)!="Unknown") events.Clear();
        if (id != 0) return warning + Value(id, db.Series(source, id, unit), events.Where(e => e.Item == id), patch).Text;
        var all = db.Prices(source, unit, Store.Cutoff);
        var sales = events.Where(x => x.Kind == "sale").ToLookup(e => e.Item);
        var ranked = stacks.GroupBy(x => x.Key.Item).Where(g => all.ContainsKey(g.Key))
            .Select(g => Value(g.Key, all[g.Key], sales[g.Key], patch, g)).Where(s => s.Quantity > 0)
            .OrderByDescending(s => s.Quick).ThenBy(s => s.Risk).ThenByDescending(s => s.Gain).ToArray();
        return warning + $"{ranked.Length} potential flips before patch review. Check each candidate for hotfixes.\n" +
            string.Join("\n", ranked.Skip(offset).Take(10).Select(x => x.Text));
    }
}
