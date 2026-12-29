namespace GoblinGPT;

sealed partial class Ledger
{
    // Mail is character-wide. Count returned units, not changes in market supply.
    internal record Outcomes(long Sold, long Expired, long Cancelled, int Records)
    {
        public bool NoSales => Records >= 5 && Sold == 0;
        public string Summary => (Records == 0 ? "Sell-through unknown" :
            $"Observed sell-through {(decimal)Sold/(Sold+Expired):P0}") +
            $" · {Sold} sold, {Expired} expired units in {Records} sale/expiry records, {Cancelled} cancelled units excluded (character-wide, last 60 days).";
    }

    readonly Dictionary<int,Outcomes> outcomes = [];
    readonly Dictionary<int,long> shortDeposits = [];
    static readonly Outcomes Empty = new(0,0,0,0);
    Outcomes Results(int id) => outcomes.GetValueOrDefault(id,Empty);

    void ReadOutcomes(IEnumerable<Store.Entry> entries)
    {
        foreach (var group in entries.Where(e => e.At >= Store.Cutoff && e.Item > 0 && e.Qty > 0 &&
                     e.Kind is "sale" or "expired" or "cancelled").GroupBy(e => e.Item))
        {
            long Units(string kind) => group.Where(e => e.Kind == kind).Sum(e => e.Qty);
            outcomes[group.Key] = new(Units("sale"),Units("expired"),Units("cancelled"),
                group.Count(e => e.Kind != "cancelled"));
        }
    }

    // Model repeated single-unit short listings. Successful deposits are returned.
    internal long? LostDeposit(int id)
    {
        var sample = Results(id);
        if (!shortDeposits.TryGetValue(id,out long deposit)) return null;
        if (deposit == 0) return 0;
        if (sample.Records < 5 || sample.Sold == 0) return null;
        return (long)Math.Ceiling((decimal)deposit * sample.Expired / sample.Sold);
    }

    long Proceeds(int id,long ask) => Math.Max(0,ask * (100-fee)/100 - (LostDeposit(id) ?? 0));

    string Exposure(int id)
    {
        var sample = Results(id);
        string reason = sample.NoSales ? "No observed sales in 5+ outcomes. Excluded from recommendations." :
            sample.Records < 5 ? "Fewer than 5 outcomes." : "";
        string cost = shortDeposits.TryGetValue(id,out var upfront)
            ? $"Short deposit per single {Money(upfront)}. " : "Short deposit unknown. ";
        return $"{sample.Summary} {cost}" + (LostDeposit(id) is long loss
            ? $"Modeled deposit loss {Money(loss)} per sale. " : "Loss unknown, excluded from estimates. ") + reason;
    }

    string SellThrough(int id,int offset)
    {
        if (id != 0) return $"{Label(id)} #{id} · {Exposure(id)}";
        var page=outcomes.OrderByDescending(x => x.Value.Records).ThenBy(x => x.Key).Skip(offset).Take(20);
        return $"{house} AH deposits · Observed mail for {outcomes.Count} items across both houses. Up to 20 items per page. Missing mail and open listings are unobserved.\n" +
            string.Join("\n",page.Select(x => $"{Label(x.Key)} #{x.Key} · {Exposure(x.Key)}"));
    }

    string Arbitrage(Store db,string source,bool unit,int item,int offset)
    {
        if (house is not ("Neutral" or "Faction")) return "Select a tagged auction house first.";
        string other = house=="Neutral" ? "Faction" : "Neutral";
        string destination=Store.FileSource(source)+"|"+other;
        if (!db.Sources().Contains(destination)) return $"No {other} scan.";
        int cut = db.Preference("fee-"+other) switch { "1"=>15, "0"=>5, _=>other=="Neutral"?15:5 };
        var target = new Ledger(db.Snapshot(destination),unit,cut,db.Entries(source));
        if (scan==0 || target.scan==0 || Now-scan>=3600 || Now-target.scan>=3600)
            return $"Need both scans under an hour old. {Age}, {target.Age}.";
        var candidates = stacks.Keys.Where(s => (item==0 || item==s.Item) &&
            target.price.ContainsKey(s.Item) && !Results(s.Item).NoSales)
            .Select(s => {
                long ask=target.price[s.Item];
                long gain=target.Proceeds(s.Item,ask)*s.Size-s.Cost;
                long? cash=target.shortDeposits.TryGetValue(s.Item,out var d) ? s.Cost+d*s.Size : null;
                return (s,ask,gain,cash);
            }).Where(x => x.gain>0 && (x.cash ?? x.s.Cost)<=Gold)
            .GroupBy(x => x.s.Item).Select(g => g.MaxBy(x => x.gain))
            .OrderByDescending(x => x.gain).ToList();
        return $"Optional trip only. Buy at {Age}, sell at {target.Age} ({cut}% cut). {candidates.Count} positive spreads for one whole stack each. Destination asks are not sales. Travel time and costs excluded.\n" +
            string.Join("\n",candidates.Skip(offset).Take(10).Select(x =>
                $"{Label(x.s.Item)} #{x.s.Item} · buy {x.s.Size} for {Money(x.s.Cost)}, list singles at {Money(x.ask)} each. " +
                $"Estimated gain {Money(x.gain)}. Cash including upfront deposits {(x.cash is long c ? Money(c) : "unknown")}. {target.Exposure(x.s.Item)}"));
    }
}
