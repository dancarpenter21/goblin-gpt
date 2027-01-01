using System.Text.RegularExpressions;
using Highs;

namespace GoblinGPT;

sealed partial class Ledger
{
    public static string Demo => $$"""
        GoblinLedger = {
        "H|1|Demo|Booty Bay|{{Now}}|50000","M|{{Now}}|4",
        "N|6359|Firefin Snapper","N|6371|Fire Oil","N|3821|Goldthorn","N|8956|Oil of Immolation",
        "B|6359|40","A|6359|1|1000","A|6371|1|3000","A|3821|5|2500","A|8956|1|8000",
        "R|1|6371|1|6359|2","R|2|8956|1|6371|1|3821|1",
        }
        """;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    record Recipe(int Output, int Yield, Dictionary<int, int> Needs, int Id=0);
    internal record Stack(int Item, int Size, long Cost);
    readonly List<Recipe> recipes = [];
    readonly Dictionary<int,string> learned = [];
    record Cooldown(long Checked, long Ready, int Charges, int Max)
    {
        // Only the next recovery is known for partially recharged recipes.
        public int Limit(long now) => Max == 0 ? 10000 :
            Math.Min(Max, Charges + (Ready > 0 && Ready <= now ? 1 : 0));
        public string Describe(long now)
        {
            string state = Max == 0 ? "no active cooldown reported" : $"{Limit(now)}/{Max} casts available";
            if (Ready > now) state += $", next at {Local(Ready)}";
            else if (Ready > 0) state += " (estimated after reset)";
            return $"{state}, checked {Local(Checked)}";
        }
        static string Local(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString("MMM dd HH:mm:ss");
    }
    readonly Dictionary<int,Cooldown> cooldowns = [];
    string CooldownInfo(int id) => cooldowns.TryGetValue(id,out var cd) ? cd.Describe(Now) : "cooldown unknown";
    string CooldownReport()
    {
        var rows = learned.Keys.Where(id => cooldowns.TryGetValue(id,out var cd) && cd.Max > 0)
            .Select(id => $"{learned[id]} (#{id}): {CooldownInfo(id)}").Order().ToList();
        int unknown = learned.Keys.Union(supported).Count(id => !cooldowns.ContainsKey(id));
        if (rows.Count == 0) rows.Add("No limited crafts recorded.");
        if (unknown > 0 || cooldowns.Count == 0) rows.Add("Cooldown coverage incomplete. Open professions and /reload.");
        return string.Join("\n",rows);
    }
    readonly Dictionary<int,(string Profession,string Color)> skills = [];
    readonly List<(string Slot,int Id,string Details)> equipment = [];
    string? player;
    readonly HashSet<int> supported = [];
    readonly Dictionary<int,long> bound = [];
    readonly Dictionary<int,(long Unbound,long Bound)> bank = [];
    DateTime? bankTime;
    readonly Dictionary<int,long> vendor = [];
    readonly List<string> professions = [];
    public Func<int,string>? PriceHistory { get; init; }
    DateTime? recipeTime;
    int listings;
    readonly Dictionary<Stack, int> stacks = [];
    readonly Dictionary<int, string> names = [];
    readonly Dictionary<int, long> net = [], price = [];
    public Dictionary<int, long> Bags { get; } = [];
    long BankStock(int id) => bankTime.HasValue ? bank.GetValueOrDefault(id).Unbound : 0;
    internal IEnumerable<int> Materials(bool includeBank) => includeBank
        ? Bags.Keys.Union(bank.Keys.Where(id => BankStock(id) > 0)) : Bags.Keys;
    public long Gold;
    readonly int fee;
    readonly Dictionary<int,string> deposits = [];
    string house = "Unknown";
    string Deposit(int id) => deposits.TryGetValue(id,out var quote)
        ? $" · {house} deposit for one (short/medium/long) {quote}" : " · deposit unknown";
    readonly long scan;
    DateTime bagTime;
    public string Character { get; } = "";
    public string Label(int id) => names.GetValueOrDefault(id, $"Item #{id}");
    public static string Money(long c) => $"{c / 10000}g {c / 100 % 100}s {c % 100}c";
    internal static string ScanAge(long stamp, long now)
    {
        if (stamp <= 0) return "No AH scan";
        long seconds = Math.Max(0, now - stamp);
        string age = $"{seconds % 60}s";
        if (seconds >= 60) age = $"{seconds / 60 % 60}m " + age;
        if (seconds >= 3600) age = $"{seconds / 3600 % 24}h " + age;
        if (seconds >= 86400) age = $"{seconds / 86400}d " + age;
        return $"AH scan: {age} ago" + (seconds >= 3600 ? " (stale)" : "");
    }
    public string Age => house + " · " + ScanAge(scan, Now);
    public string Status => $"{Age} · {SnapshotDetails}";
    internal string SnapshotDetails => $"Bags {bagTime:MMM dd HH:mm} ({Bags.Count} tradable, {bound.Count} bound) · {Money(Gold)} · {listings:N0} listings\n" +
        $"{recipes.Count} supported recipes · {learned.Keys.Except(supported).Count()} other learned · " +
        (recipeTime?.ToString("MMM dd HH:mm") ?? "Recipe time unknown") +
        (Bags.Count == 0 && bound.Count == 0 && Gold == 0 ? "\nEmpty inventory and zero gold. Use /goblin sync in game." : "") +
        (professions.Count > 0 ? "\n" + string.Join(" · ", professions) : "");

    public Ledger(string text, bool unit = false, int fee = 5, IEnumerable<Store.Entry>? entries = null)
    {
        this.fee = fee;
        if (entries != null) ReadOutcomes(entries);
        if (!text.TrimStart().StartsWith("GoblinLedger = {") || !text.TrimEnd().EndsWith('}'))
            throw new InvalidDataException("Incomplete export");
        int expected = 0, count = 0;
        foreach (Match match in Regex.Matches(text, "\"([HBANRMLTUPDGVKC]\\|[^\"\r\n]+)\""))
        {
            var a = match.Groups[1].Value.Split('|');
            int I(int n) => int.Parse(a[n]);
            long L(int n) => long.Parse(a[n]);
            switch (a[0])
            {
                case "H":
                    if (I(1) != 1) throw new InvalidDataException("Unsupported export");
                    Character = a[2] + " · " + a[3];
                    bagTime = DateTimeOffset.FromUnixTimeSeconds(L(4)).LocalDateTime;
                    Gold = L(5);
                    break;
                case "M": scan = L(1); expected = I(2); house = a.ElementAtOrDefault(4) ?? "Unknown"; break;
                case "D": shortDeposits[I(2)] = L(3); deposits[I(2)] = $"{Money(L(3))} / {Money(L(4))} / {Money(L(5))}"; break;
                case "N": names[I(1)] = a[2]; break;
                case "V": vendor[I(1)] = L(2); break;
                case "G" when a[1] == "Player":
                    player = $"Level {a[2]} {a[3]}";
                    if (a.Length > 4) player += $" · Gear captured {DateTimeOffset.FromUnixTimeSeconds(L(4)).LocalDateTime:MMM dd HH:mm}";
                    break;
                case "G": equipment.Add((a[1],I(2),a[3].Trim())); break;
                case "C" when a.Length == 6: cooldowns[I(1)] = new(L(2),L(3),I(4),I(5)); break;
                case "L":
                    learned[I(1)] = a[2];
                    if (a.Length >= 5) skills[I(1)] = (a[3],a[4]);
                    break;
                case "T": recipeTime = DateTimeOffset.FromUnixTimeSeconds(L(1)).LocalDateTime; break;
                case "B": Bags[I(1)] = L(2); break;
                case "U": bound[I(1)] = L(2); break;
                case "K" when a.Length == 2: bankTime = DateTimeOffset.FromUnixTimeSeconds(L(1)).LocalDateTime; break;
                case "K": bank[I(1)] = (L(2),L(3)); break;
                case "P": professions.Add($"{a[1]} {a[2]}/{a[3]} ({DateTimeOffset.FromUnixTimeSeconds(L(4)).LocalDateTime:MMM dd HH:mm})"); break;
                case "A":
                    int item = I(1), size = I(2);
                    long cost = L(3) * (unit ? size : 1);
                    if (item <= 0 || size <= 0 || cost <= 0) throw new InvalidDataException("Invalid listing");
                    var stack = new Stack(item, size, cost);
                    int copies = a.Length == 5 ? I(4) : 1;
                    if (copies <= 0) throw new InvalidDataException("Invalid offer count");
                    stacks[stack] = stacks.GetValueOrDefault(stack) + copies;
                    price[item] = Math.Min(price.GetValueOrDefault(item, long.MaxValue), cost / size);
                    count+=copies;
                    break;
                case "R":
                    Dictionary<int, int> needs = [];
                    for (int j = 4; j < a.Length; j += 2)
                        needs[I(j)] = needs.GetValueOrDefault(I(j)) + I(j + 1);
                    if (I(3) <= 0 || needs.Count == 0 || needs.Any(x => x.Key <= 0 || x.Value <= 0))
                        throw new InvalidDataException("Invalid recipe");
                    supported.Add(I(1));
                    recipes.Add(new(I(2), I(3), needs,I(1)));
                    break;
            }
        }
        if (Character == "" || count != expected || Gold < 0 || Bags.Values.Any(q => q < 0))
            throw new InvalidDataException("Incomplete export");
        listings = count;
        foreach (var (i, p) in price) net[i] = Proceeds(i,p);
    }

    internal string Vendor(string term, int offset)
    {
        int id = Resolve(term);
        string header = $"{Age} · Cash {Money(Gold)}";
        if (term.Length > 0)
        {
            if (id <= 0) return "Unknown item. Use the exact name or item ID.";
            header += $"\n{Label(id)} (#{id}) · ";
            if (!vendor.TryGetValue(id,out long sell)) return header + "Vendor price unknown. Scan and /reload.";
            if (sell == 0) return header + "No vendor sell value.";
            header += $"NPC pays {Money(sell)} each.";
        }
        if (scan == 0) return header + "\nScan the AH and /reload to compare buyouts.";
        if (id == 0)
        {
            int missing = price.Keys.Count(key => !vendor.ContainsKey(key));
            header += $"\n{missing} of {price.Count} listed items lack vendor prices.";
            if (missing == price.Count) return header + " Scan with the updated addon and /reload.";
        }
        var deals = stacks.Where(p => (id == 0 || p.Key.Item == id) && vendor.ContainsKey(p.Key.Item))
            .Select(p => (Offer:p.Key, Copies:p.Value, Payout:vendor[p.Key.Item] * p.Key.Size))
            .Where(x => x.Payout > x.Offer.Cost)
            .OrderByDescending(x => x.Payout - x.Offer.Cost).ThenBy(x => x.Offer.Item).ThenBy(x => x.Offer.Size).ToList();
        if (deals.Count == 0) return header + "\nNo verified below-vendor buyouts in this scan.";
        var lines = deals.Skip(offset).Take(20).Select(x =>
        {
            var s = x.Offer;
            return $"{Label(s.Item)} (#{s.Item}) · NPC {Money(vendor[s.Item])} each · {x.Copies} × stack of {s.Size} · " +
                $"buy {Money(s.Cost)}, vendor {Money(x.Payout)}, gain {Money(x.Payout-s.Cost)} per stack" +
                (s.Cost > Gold ? " (over cash)" : "");
        });
        return header + $"\n{deals.Count} profitable stack offers grouped by size and price, offset {offset}. Verify availability, ownership and NPC payout in game.\n" +
            string.Join("\n",lines);
    }

    public string Plan(string item = "all", long budget = -1)
    {
        item = item.Trim().ToLowerInvariant();
        if (item == "sellthrough") return SellThrough(0,0);
        if (item == "slots" || item == "bank slots") return SlotReport(item=="slots"?1:2);
        if (item == "status") return Status + "\n" + CooldownReport();
        if (item == "cooldowns") return CooldownReport();
        if (item == "bank" || item.StartsWith("bank "))
        {
            if (bankTime == null) return "Bank not captured. Open your character bank, wait for it to load, then /goblin sync and /reload.";
            string filter = item[4..].Trim();
            var rows = bank.Where(p => p.Key.ToString() == filter || Label(p.Key).Contains(filter,StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => Label(p.Key)).Select(p =>
                    $"{Label(p.Key)} (#{p.Key}) · {p.Value.Unbound} unbound, {p.Value.Bound} bound").ToList();
            return $"{Character} · Character bank last seen {bankTime:yyyy-MM-dd HH:mm} · {bank.Count} distinct items\n" +
                (bank.Count == 0 ? "Bank empty." : rows.Count == 0 ? "No matching bank items." : string.Join("\n",rows));
        }
        if (item is "gear" or "equipment" or "equipped")
            return player == null ? "Gear unavailable. Update the addon, /goblin sync and /reload." :
                $"{Character} · {player} · Equipped ({equipment.Count})\n" + string.Join("\n",equipment.Select(e =>
                    $"{e.Slot} · #{e.Id} {(e.Details.Length > 0 ? e.Details : Label(e.Id))}"));
        if (item == "crates" || item.StartsWith("crates ")) return CrateReport(item[6..].Trim());
        if (item.StartsWith("prices "))
        {
            var search = item[7..].Trim();
            var matches = price.Keys.Where(id => id.ToString() == search ||
                Label(id).Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(id => id.ToString() == search || Label(id).Equals(search, StringComparison.OrdinalIgnoreCase))
                .ThenBy(Label).Take(30).ToList();
            if (matches.Count == 0) return Age + " · No matching buyouts.";
            if (matches[0].ToString() == search || Label(matches[0]).Equals(search, StringComparison.OrdinalIgnoreCase))
                matches = [matches[0]];
            var offers = stacks.Where(p => matches.Contains(p.Key.Item)).ToLookup(p => p.Key.Item);
            var history = matches.Count == 1 ? "\n"+Exposure(matches[0])+PriceHistory?.Invoke(matches[0]) : null;
            return Age + " · Up to 30 matches, cheapest stacks first by unit price\n" +
                string.Join("\n", matches.Select(id => $"{Label(id)} (#{id}) · {Money(price[id])} each{Deposit(id)} · " +
                    string.Join(", ", offers[id].OrderBy(p => (decimal)p.Key.Cost / p.Key.Size).Take(3)
                        .Select(p => $"{p.Value} × stack of {p.Key.Size} for {Money(p.Key.Cost)} per stack")))) + history;
        }
        if (item == "inventory") return Status + "\n" + string.Join("\n",
            Bags.OrderBy(b => Label(b.Key)).Select(b => $"{b.Value} × {Label(b.Key)}{Deposit(b.Key)}")
                .Concat(bound.OrderBy(b => Label(b.Key)).Select(b => $"{b.Value} × {Label(b.Key)} (bound)")));
        if (item.StartsWith("recipes"))
        {
            var filter = item[7..].Trim();
            string Context(int id) => (skills.TryGetValue(id,out var skill) ? $" [{skill.Profession}, {skill.Color}]" : "") +
                $" [{CooldownInfo(id)}]";
            var rows = recipes.Select(r => $"{r.Yield} × {Label(r.Output)} ← " +
                string.Join(", ", r.Needs.Select(n => $"{n.Value} × {Label(n.Key)}")) + Context(r.Id))
                .Concat(learned.Keys.Except(supported).Select(id => $"{learned[id]} (unsupported){Context(id)}"))
                .Where(line => line.Contains(filter, StringComparison.OrdinalIgnoreCase)).Order().ToList();
            return Status + "\n" + (rows.Count == 0 ? "No matching recipes." : string.Join("\n", rows));
        }
        bool now = item == "now" || item.StartsWith("now ");
        bool carried = item == "carried" || item.StartsWith("carried ");
        if (now || carried)
            item = item.Contains(' ') ? item[(item.IndexOf(' ')+1)..].Trim() : "all";
        bool market = item == "market";
        bool broad = market || item == "combined";
        bool includeBank = !market && !now && !carried;
        long Owned(int id) => market ? 0 : Bags.GetValueOrDefault(id) + (includeBank ? BankStock(id) : 0);
        string sources = market ? "Auction materials only." : now ? "Carried materials only. No bank or purchases." :
            carried ? "Using bags, excluding bank." : bankTime.HasValue ? $"Using bags and bank (last seen {bankTime:yyyy-MM-dd HH:mm})." :
            "Using bags only. Bank not captured.";
        int target = 0;
        if (!broad && item != "all")
        {
            string Key(string s) => s.Trim().ToLowerInvariant().TrimEnd('s');
            if (!int.TryParse(item, out target))
            {
                var ids = names.Where(x => Key(x.Value) == Key(item)).ToList();
                if (ids.Count != 1) return "Choose an exact material name or item ID.";
                target = ids[0].Key;
            }
            if (Owned(target) <= 0) return $"{sources} No unbound {Label(target)} available.";
        }
        if (scan == 0) return "Open the auction house and use /goblin scan first.";
        long gold = budget < 0 ? Gold : Math.Min(Gold, budget);
        List<string> lines = [$"Bags {bagTime:MMM dd HH:mm}  •  {Age}", sources,
            $"Budget {Money(gold)} · {fee}% cut · estimated at lowest asks, assuming sale. Short single listings. Modeled expiry losses deducted where available. Missing losses excluded."];
        string Finish(string s) => string.Join('\n', lines.Append(s));
        if (target != 0)
        {
            if (net.GetValueOrDefault(target) == 0) return $"No buyout for {Label(target)}. Cannot compare with selling raw.";
            lines.Add($"{Owned(target)} × {Label(target)} raw after fees and modeled losses: {Money(net[target] * Owned(target))}{Deposit(target)}. {Exposure(target)}");
        }
        HashSet<int> focus = target == 0 ? [.. Materials(includeBank).Where(i => Owned(i)>0)] : [target];
        var depth = focus.ToDictionary(i => i, _ => 0);
        long plannedAt = Now;
        int Limit(Recipe r) => cooldowns.GetValueOrDefault(r.Id)?.Limit(plannedAt) ?? 10000;
        List<Recipe> steps = [], remaining = recipes.Where(r => Limit(r)>0).ToList();
        int blocked = recipes.Count - remaining.Count;
        if (blocked > 0) lines.Add($"{blocked} recipes excluded by crafting cooldowns.");
        if (recipes.Any(r => !cooldowns.ContainsKey(r.Id))) lines.Add("Some crafting cooldowns unknown. Verify before crafting.");
        int skipped = 0;
        while (remaining.Count > 0)
        {
            var available = depth.Keys.ToHashSet();
            var batch = remaining.Where(r => broad || available.Overlaps(r.Needs.Keys)).ToList();
            if (batch.Count == 0) break;
            foreach (var r in batch)
            {
                remaining.Remove(r);
                int o = r.Output;
                if (Results(o).NoSales || r.Needs.Keys.Append(o).Any(i => net.GetValueOrDefault(i) == 0)) { skipped++; continue; }
                if (broad)
                {
                    steps.Add(r);
                    continue;
                }
                int rank = 1 + r.Needs.Keys.Max(i => depth.GetValueOrDefault(i));
                if (depth.GetValueOrDefault(o, int.MaxValue) < rank && !focus.Contains(o)) continue;
                if (r.Needs.ContainsKey(o) || steps.Any(prev => prev.Needs.ContainsKey(o))) continue;
                depth[o] = rank;
                steps.Add(r);
            }
        }
        if (broad)
        {
            // Produce intermediates before their consumers. Drop cyclic routes.
            var producers = steps.ToLookup(r => r.Output);
            var visiting = new HashSet<int>();
            var done = new HashSet<int>();
            steps.Clear();
            bool Visit(int id)
            {
                if (done.Contains(id)) return true;
                if (!visiting.Add(id)) return false;
                foreach (var recipe in producers[id])
                    if (recipe.Needs.Keys.All(Visit)) steps.Add(recipe);
                visiting.Remove(id);
                done.Add(id);
                return true;
            }
            foreach (var group in producers) Visit(group.Key);
            int cycles = recipes.Count - blocked - skipped - steps.Count;
            if (cycles > 0) lines.Add($"{cycles} cyclic routes excluded.");
        }
        if (skipped > 0) lines.Add($"{skipped} recipes skipped for missing prices.");
        if (steps.Count == 0) return Finish("No comparable learned crafts. Open professions and sync if needed.");

        var goods = steps.SelectMany(r => r.Needs.Keys.Append(r.Output)).Distinct().Order().ToArray();
        var row = goods.Index().ToDictionary(x => x.Item, x => x.Index);
        var outputs = steps.Select(r => r.Output).ToHashSet();
        var anchors = steps.Where(r => !broad && !outputs.Overlaps(r.Needs.Keys))
            .Select(r => r.Needs.Keys.Where(focus.Contains).MaxBy(i => Owned(i) / r.Needs[i])).ToHashSet();
        var inputs = steps.SelectMany(r => r.Needs.Keys).ToHashSet();
        IEnumerable<Stack> AffordableStacks()
        {
            if (now) yield break;
            var candidates = stacks.Keys.Where(s => inputs.Contains(s.Item) && !anchors.Contains(s.Item)
                && (broad || !outputs.Contains(s.Item)) && s.Item != target && s.Cost <= gold);
            foreach (var group in candidates.GroupBy(s => (s.Item, s.Size)))
            {
                // A pricier identical stack only helps after exhausting cheaper ones.
                long remainingBudget = gold;
                foreach (var offer in group.OrderBy(s => s.Cost))
                {
                    if (offer.Cost > remainingBudget) break;
                    yield return offer;
                    if (stacks[offer] > remainingBudget / offer.Cost) break;
                    remainingBudget -= stacks[offer] * offer.Cost;
                }
            }
        }
        var buys = AffordableStacks().OrderBy(s => s.Item).ToArray();
        // Keep a feasible single-recipe plan for large markets where the solver times out.
        (long profit, long[] quantities) SingleRecipePlan()
        {
            var offers = buys.Index().OrderBy(b => (decimal)b.Item.Cost / b.Item.Size)
                .ToLookup(b => b.Item.Item);
            long best = 0;
            long[] result = [];
            foreach (var (j, recipe) in steps.Index())
            {
                var purchased = new Dictionary<int,long>();
                var available = recipe.Needs.Keys.ToDictionary(i => i, Owned);
                long spend = 0, used = 0;
                for (int n = 1, limit = Limit(recipe); n <= limit; n++)
                {
                    bool feasible = true;
                    foreach (var (id, amount) in recipe.Needs)
                    {
                        long required = (long)n * amount;
                        if (required > available[id])
                        {
                            foreach (var (k, offer) in offers[id])
                            {
                                long needed = (required - available[id] + offer.Size - 1) / offer.Size;
                                long count = Math.Min(needed, stacks[offer] - purchased.GetValueOrDefault(k));
                                count = Math.Min(count, (gold - spend) / offer.Cost);
                                if (count == 0) continue;
                                purchased[k] = purchased.GetValueOrDefault(k) + count;
                                spend += count * offer.Cost;
                                available[id] += count * offer.Size;
                                if (available[id] >= required) break;
                            }
                        }
                        if (available[id] < required) { feasible = false; break; }
                        used += Math.Clamp(Owned(id) - required + amount, 0, amount) * net[id];
                    }
                    if (!feasible || spend + (long)n * recipe.Yield * shortDeposits.GetValueOrDefault(recipe.Output) > gold) break;
                    long profit = (long)n * recipe.Yield * net[recipe.Output] - spend - used;
                    if (profit <= best) continue;
                    best = profit;
                    result = new long[steps.Count + buys.Length + goods.Length];
                    result[j] = n;
                    foreach (var (k, count) in purchased) result[steps.Count + k] = count;
                    foreach (var id in goods)
                        result[steps.Count + buys.Length + row[id]] =
                            Math.Max(0, Owned(id) - (long)n * recipe.Needs.GetValueOrDefault(id)) +
                            (id == recipe.Output ? (long)n * recipe.Yield : 0);
                }
            }
            return (best, result);
        }

        // Reserve cash only for new output. Extra columns model max(retained - owned, 0)
        // so using existing intermediates cannot create fictitious spending money.
        var reserve = outputs.Where(i => shortDeposits.GetValueOrDefault(i)>0).Order().Index()
            .ToDictionary(x => x.Item, x => goods.Length+1+x.Index);
        List<int> start = [], index = [];
        List<double> values = [], objective = [], caps = [];
        void Column(double cap, double cost)
        {
            start.Add(index.Count);
            caps.Add(cap);
            objective.Add(cost);
        }
        void Entry(int i, double value) { index.Add(i); values.Add(value); }
        foreach (var r in steps)
        {
            Column(Limit(r), 0.001);
            Entry(row[r.Output], r.Yield);
            foreach (var (i, q) in r.Needs) Entry(row[i], -q);
        }
        foreach (var b in buys)
        {
            Column(stacks[b], b.Cost);
            Entry(row[b.Item], b.Size);
            Entry(goods.Length, -b.Cost);
        }
        foreach (var i in goods)
        {
            Column(outputs.Contains(i) ? 1e30 : Owned(i), -net[i]);
            Entry(row[i], -1);
            if (reserve.TryGetValue(i,out int constraint)) Entry(constraint,-1);
        }
        foreach (var (i,constraint) in reserve)
        {
            Column(1e30,0);
            Entry(goods.Length,-shortDeposits[i]);
            Entry(constraint,1);
        }
        start.Add(index.Count);
        var model = new HighsModel
        {
            sense = HighsObjectiveSense.kMinimize,
            a_format = HighsMatrixFormat.kColwise,
            astart = [.. start],
            aindex = [.. index],
            avalue = [.. values],
            colcost = [.. objective],
            collower = new double[caps.Count],
            colupper = [.. caps],
            rowlower = [.. goods.Select(i => -(double)Owned(i)), -gold, .. reserve.Keys.Select(i => -(double)Owned(i))],
            rowupper = [.. Enumerable.Repeat(1e30, goods.Length + 1 + reserve.Count)],
            highs_integrality = [.. Enumerable.Repeat(1, caps.Count)]
        };
        using var solver = new HighsLpSolver();
        solver.setBoolOptionValue("output_flag", 0);
        solver.setDoubleOptionValue("time_limit", 4);
        solver.setDoubleOptionValue("mip_rel_gap", 0);
        solver.passMip(model);
        solver.run();
        bool optimal = solver.GetModelStatus() == HighsModelStatus.kOptimal;
        if (!optimal && solver.GetModelStatus() != HighsModelStatus.kTimeLimit)
            return Finish("Solver could not build a plan. Try a single item.");
        var solution = solver.getSolution().colvalue;
        bool valid = solution.Length == caps.Count && !solution.Where((v,j) =>
            !double.IsFinite(v) || Math.Abs(v - Math.Round(v)) > 0.00001 ||
            Math.Round(v) < 0 || Math.Round(v) > caps[j]).Any();
        if (!valid && (optimal || !broad))
            return Finish("No verified plan available. Try a smaller budget.");
        var x = valid ? solution.Select(v => (long)Math.Round(v)).ToArray() : new long[caps.Count];
        if (broad && !optimal)
        {
            var fallback = SingleRecipePlan();
            long candidate = goods.Sum(i => (x[steps.Count + buys.Length + row[i]] - Owned(i)) * net[i])
                - buys.Index().Sum(b => x[steps.Count + b.Index] * b.Item.Cost);
            if (fallback.profit > 0 && fallback.profit > candidate) x = fallback.quantities;
        }
        var stock = goods.ToDictionary(i => i, Owned);
        List<string> actions = [];
        foreach (var id in goods)
        {
            long used = Owned(id) - x[steps.Count + buys.Length + row[id]];
            if (used <= 0) continue;
            long carriedCount = Math.Min(used, Bags.GetValueOrDefault(id));
            if (carriedCount > 0) actions.Add($"Use {carriedCount} × {Label(id)} from bags");
            if (used > carriedCount) actions.Add($"Withdraw {used-carriedCount} × {Label(id)} from bank");
        }
        long spend = 0;
        foreach (var (j, b) in buys.Index())
        {
            long n = x[steps.Count + j];
            if (n == 0) continue;
            spend += n * b.Cost;
            stock[b.Item] += n * b.Size;
            actions.Add($"Buy {n} × stack of {b.Size} {Label(b.Item)} for {Money(n * b.Cost)} total");
        }
        foreach (var (j, r) in steps.Index())
        {
            long n = x[j];
            if (n == 0) continue;
            stock[r.Output] += n * r.Yield;
            foreach (var (i, q) in r.Needs)
            {
                stock[i] -= n * q;
                if (stock[i] < 0) return Finish("Insufficient ingredients. Try a smaller budget.");
            }
            actions.Add($"Craft {n} × {Label(r.Output)} → {n * r.Yield} units");
        }
        long extra = -spend, upfront = 0;
        bool missingDeposit = false;
        foreach (var i in goods)
        {
            long q = x[steps.Count + buys.Length + row[i]];
            if (q < 0 || stock[i] < q || spend > gold) throw new InvalidDataException("Plan failed stock validation");
            extra += (q - Owned(i)) * net[i];
            long sell = q - Owned(i);
            if (sell > 0 && outputs.Contains(i))
            {
                if (shortDeposits.TryGetValue(i,out var deposit)) upfront += deposit * sell;
                else missingDeposit = true;
                actions.Add($"Sell {sell} × {Label(i)} at {Money(price[i])} each. {Exposure(i)}");
            }
        }
        if (!optimal) lines.Add("Time limit reached. A better plan may exist.");
        if (extra <= 0) return Finish(optimal ? "No priced craft beats selling raw within budget." : "No profitable plan found in time.");
        lines.Add((market ? "Estimated profit: +" : "Extra vs raw: +") + Money(extra));
        lines.Add($"Spend: {Money(spend)}");
        lines.Add($"Upfront short deposits {Money(upfront)}" + (missingDeposit ? " plus unquoted items." : "."));
        if (spend + upfront > gold) lines.Add("Over budget including deposits. Do not execute the full batch.");
        return Finish(string.Join('\n', actions));
    }
}
