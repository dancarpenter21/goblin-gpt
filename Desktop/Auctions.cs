using Entry = GoblinGPT.Store.Entry;

namespace GoblinGPT;

sealed partial class Store
{
    internal Dictionary<long,string> Tests(string source)
    {
        using var q=Command("SELECT auction,label FROM auction_tests WHERE source=$0 AND first_seen>=$1",FileSource(source),Cutoff);
        using var r=q.ExecuteReader();
        Dictionary<long,string> result=[];
        while(r.Read()) result[r.GetInt64(0)]=r.GetString(1);
        return result;
    }

    internal string TagAuction(string source,long id,string label)
    {
        label=label.Trim();
        if(id<=0 || label.Length is 0 or >80 || label.Any(char.IsControl))
            return "Give an auction ID and a test name of 1 to 80 characters.";
        string file=FileSource(source);
        var evidence=Entries(file).Where(e=>e.Kind is "posted" or "listing" or "ah-sold" or "ah-expired" or "ah-cancelled" or "ah-unknown")
            .Where(e=>e.Detail==id.ToString() || e.Detail.StartsWith($"auction={id} ",StringComparison.Ordinal)).ToList();
        if(evidence.Count==0) return "No matching personal listing for this character in the last 60 days. Save with /reload in WoW and check again.";
        if(label=="-")
        {
            Exec("DELETE FROM auction_tests WHERE source=$0 AND auction=$1",file,id);
            return $"Auction {id} is untagged. Its history is unchanged.";
        }
        Exec("INSERT OR IGNORE INTO auction_tests VALUES($0,$1,$2,$3)",file,id,evidence.Min(e=>e.At),label);
        string saved=Tests(file)[id];
        return saved==label ? $"Tagged auction {id} as {saved}." :
            $"Auction {id} already belongs to {saved}. To change it, use /experiment #{id} - first.";
    }
}

sealed partial class Ledger
{
    internal Func<long,string,string>? TagExperiment { get; init; }
    static string Field(string detail,string name) =>
        detail.Split(' ').FirstOrDefault(x=>x.StartsWith(name+"=",StringComparison.Ordinal))?[(name.Length+1)..] ?? "?";

    sealed class Auction(long key)
    {
        public long Key = key;
        public int Item;
        public string House = "?", Trial = "";
        public long Qty, Remaining, Sold, Ask, End, Last, LastAH, Posted, PostPrice;
        public string Basis="?";
        public string State = "posted";
        public List<string> History = [];
        public List<Entry> Mail = [];
        public long? Relist;
        public void Note(Entry e,string text)
        {
            Last=Math.Max(Last,e.At);
            History.Add($"{DateTimeOffset.FromUnixTimeSeconds(e.At).LocalDateTime:MM-dd HH:mm} {text}");
        }
        public bool PriceFits(Entry e)
        {
            if(e.Kind!="sale" || PostPrice<=0 || !long.TryParse(Field(e.Detail,"fee"),out long fee)) return true;
            decimal gross=(decimal)e.Copper+fee;
            // A winning bid may be lower than buyout. Exclude only impossible overages.
            return Basis switch {
                "unit"=>gross<=(decimal)PostPrice*e.Qty,
                "buyout"=>gross<=PostPrice,
                _=>true
            };
        }
        public void Observe(Entry e)
        {
            if (e.Item>0) Item=e.Item;
            string house=Field(e.Detail,"house");
            if (house is "Faction" or "Neutral") House=house;
            if (e.Kind=="posted")
            {
                Posted=e.At;
                PostPrice=e.Copper;
                Basis=Field(e.Detail,"basis");
                Qty=Math.Max(Qty,e.Qty);
                Note(e,e.Item==0?"posted":$"posted x{e.Qty} {Money(e.Copper)} {e.Detail}");
                return;
            }
            LastAH=e.At;
            if (e.Kind=="missing") { if (State is "posted" or "active") State="unresolved"; Note(e,"absent"); return; }
            if (e.Kind=="cancel") { State="cancelled"; Note(e,"cancel signal"); return; }
            string state=e.Kind switch {
                "ah-sold"=>"sold", "ah-expired"=>"expired", "ah-cancelled"=>"cancelled",
                "ah-unknown"=>"unresolved", _=>"active"
            };
            if (state=="active" && State=="cancelled") Note(e,"listed after cancellation signal");
            if (e.Qty>0) Qty=Math.Max(Qty,e.Qty);
            string seconds=Field(e.Detail,"seconds");
            if (long.TryParse(seconds,out long left) && left>=0 && left<60*86400) End=e.At+left;
            if (state!=State || Remaining!=e.Qty || Ask!=e.Copper)
                Note(e,$"AH {state} x{e.Qty} {Field(e.Detail,"basis")} {(e.Copper>0?Money(e.Copper):"?")} deposit(c)={Field(e.Detail,"deposit")} remaining(s)={seconds}");
            Last=e.At;
            Remaining=e.Qty;
            Ask=e.Copper;
            State=state;
        }
    }

    // Rebuild from the character's retained journal. Keep inferred links out of
    // the financial ledger so a later observation can change the match safely.
    internal string Auctions(IEnumerable<Entry> entries,int item,int offset,string? trial=null,
        Dictionary<long,string>? tags=null,Func<string,int,long,Store.Point?>? benchmark=null)
    {
        var events=entries.Where(e=>e.At>=Store.Cutoff).OrderBy(e=>e.At).ThenBy(e=>e.Seq).ToList();
        Dictionary<long,Auction> listings=[];
        Dictionary<long,Auction> receipts=[];
        List<Auction> separate=[];
        foreach(var e in events)
        {
            if(e.Kind is "collected" or "returned")
            {
                if(long.TryParse(Field(e.Detail,"receipt"),out var seq) && receipts.TryGetValue(seq,out var owner))
                    owner.Note(e,e.Kind+(e.Copper>0?" "+Money(e.Copper)+" including any refund":""));
                continue;
            }
            if(e.Kind is "sale" or "expired" or "cancelled")
            {
                string result=e.Kind=="sale"?"sold":e.Kind;
                var matches=listings.Values.Where(a=>e.Item>0 && a.Item==e.Item && e.Qty>0 &&
                    a.Qty-a.Sold>=e.Qty && a.PriceFits(e) && (a.State==result || a.State is "active" or "posted" or "unresolved") &&
                    !a.Mail.Any(m=>m.Kind!="sale") &&
                    (e.Kind=="sale" || a.Qty-a.Sold==e.Qty)).Take(2).ToArray();
                bool linked=matches.Length==1;
                var a=linked?matches[0]:new Auction(0){Item=e.Item,Qty=e.Qty,State=result};
                if(!linked) separate.Add(a);
                a.Mail.Add(e);
                receipts[e.Seq]=a;
                if(e.Kind=="sale") a.Sold+=e.Qty;
                a.Note(e,$"mail #{e.Seq} {result} x{e.Qty}"+(e.Kind=="sale"?$" net {Money(e.Copper)} {e.Detail}":"")+
                    (linked?" (possible match)":matches.Length>1?" (ambiguous)":" (unlinked)"));
                continue;
            }
            if(e.Kind is not ("posted" or "listing" or "missing" or "cancel" or "ah-sold" or "ah-expired" or "ah-cancelled" or "ah-unknown")) continue;
            if(!long.TryParse(Field(e.Detail,"auction"),out long key)) long.TryParse(e.Detail,out key);
            if(key<=0) continue;
            if(!listings.TryGetValue(key,out var listing)) listings[key]=listing=new(key);
            bool first=listing.Item==0;
            listing.Observe(e);
            if(first && listing.Item>0 && listing.House!="?" && listing.State is "posted" or "active")
            {
                var prior=listings.Values.Where(a=>a.Item==listing.Item && a.House==listing.House &&
                    a.Qty-a.Sold==listing.Qty && e.At-a.Last<=86400 &&
                    (a.State is "cancelled" or "expired" || a.Mail.Any(m=>m.Kind is "expired" or "cancelled"))).Take(2).ToArray();
                if(prior.Length==1) listing.Relist=prior[0].Key;
            }
        }
        if(tags!=null)
            foreach(var (key,label) in tags)
                if(listings.TryGetValue(key,out var tagged)) tagged.Trial=label;
        var rows=listings.Values.Concat(separate).Where(a=>item==0 || a.Item==item)
            .Where(a=>trial==null || a.Trial!="" && (trial=="" || a.Trial.Equals(trial,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(a=>a.Last).ToList();
        string Describe(Auction a)
        {
            string state=a.State;
            if(state=="posted" && Store.Now-a.Last>48*3600) state="unresolved";
            if(state=="active" && (a.End>0 && a.End<=Store.Now || Store.Now-a.LastAH>48*3600)) state="unresolved";
            if(a.Key>0 && a.Mail.Count>0 && state is "active" or "posted" or "unresolved")
                state="last AH "+state+"; possible "+(a.Sold>0?(a.Sold<a.Qty?"partial sale":"sale"):a.Mail.Last().Kind);
            if(a.State=="sold" && a.Mail.Count==0) state+="; payment unverified";
            string id=a.Key>0?$"auction {a.Key} {a.House}":"mail only";
            string relist=a.Relist.HasValue?$" possible relist of {a.Relist}":"";
            string tag=a.Trial==""?"":$"test={a.Trial} ";
            string market="";
            if(a.Trial!="" && a.Posted>0 && a.Item>0 && a.House!="?" && benchmark?.Invoke(a.House,a.Item,a.Posted) is { } point)
                market=$"prior scan {(a.Posted-point.At)/60} min earlier: {Money(point.Ask)}/unit, {point.Quantity} available. ";
            return $"{market}{tag}{id} · {(a.Item>0?Label(a.Item)+" #"+a.Item:"unknown item")} x{a.Qty} · {state}{relist} · last observed {DateTimeOffset.FromUnixTimeSeconds(a.Last).LocalDateTime:g} · "+string.Join(" → ",a.History);
        }
        if(trial!=null)
        {
            var sold=rows.Where(a=>a.State=="sold").ToList();
            var invoices=rows.SelectMany(a=>a.Mail).Where(e=>e.Kind=="sale").ToList();
            if(rows.Count==0) return "No matching tagged auctions in the last 60 days (0 attempts).";
            return $"60-day experiments across houses: {rows.Count} attempts, {rows.Sum(a=>a.Qty)} known listed units. "+
                $"AH confirms {sold.Count} sold listings ({sold.Sum(a=>a.Remaining)} units), {rows.Count(a=>a.State=="expired")} expired, {rows.Count(a=>a.State=="cancelled")} cancelled. "+
                $"Possible matching mail (may overlap AH): {invoices.Sum(e=>e.Qty)} sold units, net {Money(invoices.Sum(e=>e.Copper))} before lost deposits. Ambiguous mail excluded. Times are observations.\n"+
                string.Join("\n",rows.Skip(offset).Take(20).Select(Describe));
        }
        var sales=events.Where(e=>e.Kind=="sale" && (item==0 || e.Item==item)).ToList();
        return $"Last 60 days, both houses. {rows.Count} rows. Mail confirms {sales.Sum(e=>e.Qty)} sold units, net {Money(sales.Sum(e=>e.Copper))} before lost deposits. AH and mail may overlap. Only explicit collection confirms pickup. Times are observations.\n"+
            string.Join("\n",rows.Skip(offset).Take(20).Select(Describe));
    }
}
