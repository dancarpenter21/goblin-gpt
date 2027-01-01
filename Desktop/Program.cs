using System.Windows;

namespace GoblinGPT;

static class Program
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoblinGPT");
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args is ["--test-owned",var ownedPath]) { LinkTest.Owned(ownedPath); return 0; }
            if (args is ["--test-market",var marketPath]) return MarketLinkTest.Replay(marketPath);
            if (args is ["--check-owned"]) return LinkCapture.CheckOwned();
            if (args is ["--check-bars"]) return LinkProbe.Live();
            if (args is ["--test-bars",var fixture]) return LinkProbe.Replay(fixture);
            if (args is ["--check-link"]) return LinkTest.CheckWindow();
            if (args.Length > 0 && args[0] == "--test")
            {
                Test(args.Contains("--live"),args.Contains("--tools")).GetAwaiter().GetResult();
                if(args.Length==3 && args[1]=="--link") LinkTest.Run(args[2]);
                if(args.Contains("--research"))
                {
                    string research=Forever.Search("").GetAwaiter().GetResult();
                    if(!research.Contains("https://us.forums.blizzard.com/en/wow/t/")) throw new Exception(research);
                    Console.WriteLine("PASS Blizzard Forever search with source links");
                }
                if(args.Length==3 && args[1]=="--auctions")
                {
                    var temp=Directory.CreateTempSubdirectory("GoblinAuctions");
                    try
                    {
                        using var db=new Store(temp.FullName);
                        string file=args[2];
                        db.Import(file);
                        db.Import(file);
                        var ledger=new Ledger(db.Snapshot(file+"|Faction"));
                        Console.WriteLine(ledger.Analytics(db,file,false,"auctions","",0));
                    }
                    finally { temp.Delete(true); }
                }
                if(args.Length==3 && args[1]=="--benchmark") Benchmark(args[2]);
                if(args.Length==3 && args[1]=="--journal") CheckJournal(args[2]);
                if (args.Length == 3 && args[1] == "--snapshot")
                {
                    var snapshot = new Ledger(File.ReadAllText(args[2]));
                    Console.WriteLine(snapshot.Status);
                    Console.WriteLine(snapshot.Plan("crates 248696"));
                    Console.WriteLine(snapshot.Plan("market", 1000000));
                    Console.WriteLine(snapshot.Plan("combined", 1000000));
                }
                return 0;
            }
            var app = new Application();
            if (args.Length == 2 && args[0] == "--preview")
            {
                var temp = Directory.CreateTempSubdirectory("GoblinPreview");
                MainWindow? window = null;
                try
                {
                    window = new MainWindow(temp.FullName);
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = -10000;
                    window.ShowInTaskbar = false;
                    window.ShowActivated = false;
                    window.Show();
                    window.CheckChats();
                    window.Measure(new Size(window.Width, window.Height));
                    window.Arrange(new Rect(0, 0, window.Width, window.Height));
                    window.UpdateLayout();
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(window);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(args[1]);
                    png.Save(file);
                    window.CheckWorkingThreads();
                    window.CheckImages();
                    window.CheckCharacterSelection();
                    return 0;
                }
                finally
                {
                    window?.Close();
                    temp.Delete(true);
                }
            }
            return app.Run(new MainWindow());
        }
        catch (Exception ex)
        {
            if (args.Length > 0) Console.Error.WriteLine(ex);
            else MessageBox.Show(ex.Message, "GoblinGPT");
            return 1;
        }
    }

    static async Task Test(bool live,bool tools)
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }
        var demo = new Ledger(Ledger.Demo);
        Check(Ledger.ScanAge(0, 100) == "No AH scan" &&
              Ledger.ScanAge(101, 100) == "AH scan: 0s ago" &&
              Ledger.ScanAge(100, 3699) == "AH scan: 59m 59s ago" &&
              Ledger.ScanAge(100, 3700) == "AH scan: 1h 0m 0s ago (stale)" &&
              Ledger.ScanAge(100, 90162) == "AH scan: 1d 1h 1m 2s ago (stale)", "live AH scan age");
        var crates = new Ledger("""
            GoblinLedger = {
            "H|1|Demo|Booty Bay|1|50000","M|1|3","U|248683|1","B|2770|14","B|2771|20",
            "A|2770|4|300","A|2770|3|250","A|2770|3|250",
            }
            """);
        string ore = crates.Plan("crates copper ore");
        Check(ore.Contains("#248683 · 1 held · Spend 0g 5s 0c") && ore.Contains("2 × stack of 3") &&
            ore.Contains("Tin Ore 20/20 · Ready"), "crate shortages, bound crate and whole stack cost");
        crates.Bags[2770] = 0;
        Check(crates.Plan("crates 248683").Contains("Cost unknown"), "finite crate supply");
        Check(demo.Plan("crates").Contains("30 crate types") &&
            demo.Plan("crates Mountain Silversage").Contains("Mountain Silversage 0/20"), "Crationeer catalog");
        var empty = new Ledger(Ledger.Demo.Replace("B|6359|40", "L|500|Unpriced craft").Replace("A|6359|1|1000","A|6359|4|4000"));
        Check(empty.Plan("recipes").Contains("Unpriced craft") && empty.Plan("recipes firefin").Contains("Fire Oil"), "browse learned recipes without bags");
        var equipped = new Ledger("""
            GoblinLedger = {
            "H|1|Test|Realm|123|0","G|Player|28|Rogue","G|Hands|42|Gloves Agility 3","G|Feet|43|","N|43|Boots",
            "L|10|Gloves|Leatherworking|yellow","R|10|42|1|50|2","N|42|Gloves",
            "L|11|Robe|Tailoring|gray","L|12|Helm|Blacksmithing|unknown"
            }
            """);
        Check(equipped.Plan("gear").Contains("Gloves Agility 3") && equipped.Plan("gear").Contains("Boots") &&
            !equipped.Plan("inventory").Contains("Gloves") && demo.Plan("gear").Contains("unavailable"), "equipped gear separate from bags");
        Check(equipped.Plan("recipes leatherworking").Contains("Gloves") && equipped.Plan("recipes yellow").Contains("Gloves") &&
            equipped.Plan("recipes tailoring").Contains("Robe") && !equipped.Plan("recipes tailoring").Contains("Helm") &&
            equipped.Plan("recipes blacksmithing").Contains("Helm"), "recipe profession and difficulty filters");
        Check(empty.Plan("prices Firefin").Contains("stack of 4"), "auction lookup");
        long stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Ledger Timed(long ready, int charges) => new(Ledger.Demo.Replace("R|1|",
            $"L|1|Fire Oil|Alchemy|green\",\"C|1|{stamp}|{ready}|{charges}|3\",\"R|1|"));
        var locked = Timed(stamp+600,0);
        Check(locked.Plan("cooldowns").Contains("Fire Oil (#1): 0/3") &&
            locked.Plan("recipes fire oil").Contains("next at") && !locked.Plan("all").Contains("Craft ") &&
            Timed(stamp+600,2).Plan("all").Contains("Craft 2 × Fire Oil") &&
            Timed(stamp-1,0).Plan("all").Contains("Craft 1 × Fire Oil") &&
            demo.Plan("recipes").Contains("cooldown unknown"), "craft cooldowns, charges, expiry and legacy snapshots");
        Check(demo.Plan("bank").Contains("not captured") &&
            new Ledger(Ledger.Demo.Replace("B|6359|40","K|123")).Plan("bank").Contains("Bank empty"), "unknown versus empty bank");
        string vendorData = """
            GoblinLedger = {
            "H|1|Test|Realm|123|90","M|123|5","N|1|Ore","V|1|51","V|2|0",
            "A|1|2|100|2","A|1|2|102","A|2|1|1","A|3|1|1"
            }
            """;
        var vendorLedger = new Ledger(vendorData,fee:15);
        string deals = vendorLedger.Vendor("",0);
        Check(deals.Contains("1 of 3") && deals.Contains("2 × stack of 2") && deals.Contains("gain 0g 0s 2c per stack") &&
            deals.Contains("over cash") && !vendorLedger.Vendor("",1).Contains("per stack"), "vendor spread, coverage, copies and break-even exclusion");
        Check(vendorLedger.Vendor("ore",0).Contains("NPC pays 0g 0s 51c") && vendorLedger.Vendor("2",0).Contains("No vendor") &&
            vendorLedger.Vendor("3",0).Contains("unknown") && new Ledger(vendorData,true).Vendor("",0).Contains("No verified") &&
            demo.Vendor("",0).Contains("updated addon"), "vendor lookup, zero, missing, unit prices and legacy scans");
        Check(empty.Plan("market", 4000).Contains("Craft 2 × Fire Oil") && !empty.Plan("market", 3999).Contains("Buy "), "purchased materials and stack budget");
        Check(!demo.Plan("market", 0).Contains("Craft ") && demo.Plan("combined", 0).Contains("Craft "), "inventory mode isolation");
        var stored = new Ledger(Ledger.Demo.Replace("B|6359|40", """B|6359|2","K|123","K|6359|4|80","K|3821|2|5"""));
        string mixed = stored.Plan("all",0);
        Check(mixed.Contains("Use 2 × Firefin Snapper from bags") && mixed.Contains("Withdraw 4 × Firefin Snapper") &&
            mixed.Contains("Withdraw 2 × Goldthorn") && mixed.Contains("Craft 3 × Fire Oil") &&
            mixed.Contains("Craft 2 × Oil of Immolation") && !mixed.Contains("Buy "), "bags first, unbound bank only and chained crafts");
        Check(stored.Plan("combined",0).Contains("Withdraw 4 × Firefin Snapper") &&
            stored.Plan("6359",0).Contains("6 × Firefin Snapper raw") && stored.Materials(true).Contains(3821) &&
            !stored.Materials(false).Contains(3821) && stored.Plan("3821").Contains("2 × Goldthorn raw"), "bank in Invest and material picker");
        string immediate = stored.Plan("now all");
        Check(immediate.Contains("Craft 1 × Fire Oil") && !immediate.Contains("Buy ") && !immediate.Contains("Withdraw") &&
            !stored.Plan("carried combined",0).Contains("Withdraw") && !stored.Plan("market",0).Contains("Craft ") &&
            stored.Plan("carried 3821").Contains("No unbound"), "carried-only and auction-only scopes");
        var onlyBank = new Ledger(Ledger.Demo.Replace("B|6359|40", """K|123","K|6359|40|0"""));
        Check(onlyBank.Plan().Contains("+4g 2s 50c") && onlyBank.Plan("Firefin Snapper").Contains("Withdraw 40") &&
            !onlyBank.Plan("now").Contains("Craft ") && demo.Plan().Contains("Bank not captured"), "bank-only and legacy snapshots");
        string plan = demo.Plan("Firefin Snappers");
        Console.WriteLine(plan);
        Check(plan.Contains("+4g 2s 50c") && plan.Contains("Sell 15 × Fire Oil") && plan.Contains("Craft 5 × Oil of Immolation"), "multi-step plan");
        Check(demo.Plan("all", 2499).Contains("+1g 90s 0c") && !demo.Plan("6359", 0).Contains("Buy "), "whole stacks and budget");
        Check(new Ledger(Ledger.Demo, true).Plan().Contains("+3g 2s 50c"), "unit pricing");
        Check(new Ledger(Ledger.Demo.Replace("1|1000", "1|90000")).Plan().Contains("No priced craft"), "raw sale");
        Check(new Ledger(Ledger.Demo.Replace("A|6359", "A|8888")).Plan("6359").Contains("No buyout"), "missing price");
        Check(new Ledger(Ledger.Demo.Replace("}", "\"R|3|6359|100|6371|1\",}")).Plan().Contains("+4g 2s 50c"), "cycle");
        var temp = Directory.CreateTempSubdirectory("GoblinTest");
        try
        {
            using (var legacy = new Microsoft.Data.Sqlite.SqliteConnection(
                $"Data Source={Path.Combine(temp.FullName,"ledger.sqlite")};Pooling=False"))
            {
                legacy.Open();
                using var seed = legacy.CreateCommand();
                seed.CommandText = """
                    CREATE TABLE history(source TEXT,speaker TEXT,message TEXT);
                    INSERT INTO history VALUES ('demo','You','margin'),('alt','You','private'),('demo','GoblinGPT','84g');
                    """;
                seed.ExecuteNonQuery();
            }
            using (var initial = new Store(temp.FullName))
            {
                Check(initial.Chats("demo").Count==0 && initial.Chats("alt").Count==0,"legacy chat reset");
                var id = initial.Create("demo","Margin");
                initial.Save(id,"You","margin");
                initial.Save(id,"GoblinGPT","84g");
                initial.State(id,true,true);
                initial.Save(id,"You","must not save");
            }
            // Recreate the pre-preview schema with an existing archived conversation.
            using (var old = new Microsoft.Data.Sqlite.SqliteConnection(
                $"Data Source={Path.Combine(temp.FullName,"ledger.sqlite")};Pooling=False"))
            {
                old.Open();
                using var downgrade = old.CreateCommand();
                downgrade.CommandText = "ALTER TABLE messages DROP COLUMN preview; PRAGMA user_version=1;";
                downgrade.ExecuteNonQuery();
            }
            using (var upgraded = new Store(temp.FullName))
            {
                var archived = upgraded.Chats("demo").Single();
                Check(upgraded.Transcript(archived.Id).All(m => m.Preview == null), "existing messages upgrade without images");
                var images = upgraded.Create("images","Screenshot");
                upgraded.Save(images,"You","[Image attached]\nQuestion",[1,2,3]);
                upgraded.State(images,true,true);
            }
            using var db = new Store(temp.FullName);
            var previous = db.Chats("demo").Single();
            Check(db.Transcript(db.Chats("images").Single().Id).Single().Preview is [1,2,3], "archived preview survives restart");
            Check(previous.Archived && previous.Settled &&
                db.History(previous.Id).Select(x=>x.Body).SequenceEqual(new[]{"margin","84g"}), "migration, restart and archive");
            db.State(previous.Id,previous.Settled,false);
            Check(db.Chats("demo").Single().Settled,"restore to settled");
            for (int i=0;i<45;i++) db.Save(previous.Id,"You","follow up " + i);
            Check(!db.Chats("demo").Single().Settled,"send reactivates");
            var other = db.Create("demo","Other");
            db.Save(other,"You","private");
            using (var restarted = new Store(temp.FullName))
            {
                var memory = restarted.Recall(previous.Id);
                Check(!memory.Context().Contains("84g") && memory.Search("84G",0).Contains("84g")
                    && memory.Search("private",0)=="" && memory.Context().Contains("follow up 44") && restarted.Recall(previous.Id).Context().Contains("follow up 6"),"isolated recall after restart");
            }
            string path = Path.Combine(temp.FullName, "GoblinGPT.lua");
            File.WriteAllText(path, Ledger.Demo);
            Check(db.Import(path) && !db.Import(path), "snapshot deduplication");
            Check(db.PriceHistory(path, 3821, false).Contains("0g 5s 0c") &&
                db.PriceHistory(path, 3821, true).Contains("0g 25s 0c"), "price history in both modes");
            File.WriteAllText(path, Ledger.Demo[..^2]);
            try { db.Import(path); } catch (InvalidDataException) { }
            Check(new Ledger(db.Snapshot(path)).Gold == 50000, "incomplete export preserves last scan");
            long chat = db.Create(path,"Test");
            db.Save(chat, "You", "Hello");
            Check(db.History(chat).Single() == ("You", "Hello"), "chat history");
            AnalyticsTests(db,path);
            string both=path+".houses";
            long now=Store.Now;
            File.WriteAllText(both,$$"""
                GoblinLedger = {
                "H|1|Trader|Test|{{now}}|7000","B|42|8","N|99|",
                "E|1|{{now-8}}|posted|42|5|1100|auction=88 house=Faction basis=buyout",
                "E|2|{{now-7}}|listing|42|5|1100|auction=88 house=Faction",
                "E|3|{{now-6}}|ah-sold|42|5|1100|auction=88 house=Faction",
                "E|4|{{now-5}}|sale|42|5|1045|fee=55 deposit=10",
                "E|5|{{now-4}}|collected|0|0|1055|receipt=4",
                "J|1|{{now-10}}|2|42,5,1000,2|Faction",
                "J|2|{{now}}|1|42,5,2000,1|Neutral",
                "M|{{now}}|1|2|Neutral","A|42|5|2000",
                "D|Faction|42|11|22|44","D|Neutral|42|55|110|220"}
                """);
            db.Import(both);
            string faction=both+"|Faction", neutral=both+"|Neutral";
            Check(db.PriceHistory(faction,42,false).Contains("0g 4s 0c each") &&
                db.PriceHistory(neutral,42,false).Contains("0g 2s 0c each"),"latest opposite-house comparison");
            var f=new Ledger(db.Snapshot(faction));
            var n=new Ledger(db.Snapshot(neutral));
            Check(db.TagAuction(faction,88,"Five ore").StartsWith("Tagged") && !db.Import(both) &&
                db.TagAuction(faction,88,"Other").Contains("already belongs") && db.Tests(path).Count==0 &&
                db.TagAuction(path,88,"Other").StartsWith("No matching"),"desktop tags survive reimport and stay character-specific");
            using(var reader=db.OpenReader())
            {
                string trial=f.Analytics(reader,faction,false,"experiments","five ore",0);
                Check(trial.Contains("test=Five ore") && trial.Contains("1 sold listings (5 units)") &&
                    trial.Contains("prior scan") && trial.Contains("10 available") && trial.Contains("collected") &&
                    f.Analytics(reader,faction,false,"auctions","",0).Contains("auction 88") &&
                    f.Analytics(reader,faction,false,"experiments","Other",0).Contains("0 attempts"),"experiments join scan context, outcomes and receipts");
            }
            db.TagAuction(faction,88,"-");
            Check(db.Tests(faction).Count==0 && db.Entries(faction).Count==5,"untag preserves history");
            Check(db.Sources().Contains(faction) && db.Sources().Contains(neutral) &&
                db.Series(faction,42,false).Single().Ask==200 && db.Series(neutral,42,false).Single().Ask==400 &&
                !db.Gaps(faction) && db.Series(both,42,false).Count==0,"house isolation");
            Check(f.Bags[42]==8 && n.Bags[42]==8 && f.Plan("prices 42").Contains("2 × stack of 5") &&
                f.Plan("prices 42").Contains("11c") && n.Plan("prices 42").Contains("55c") &&
                !n.Plan("prices 42").Contains("11c"),"separate deposits and depth with shared bags");
            var outcomes = new List<Store.Entry> {
                new(now,"sale",42,2,300,""),new(now,"sale",42,1,150,""),new(now,"sale",42,1,150,""),
                new(now,"expired",42,1,0,""),new(now,"expired",42,1,0,""),
                new(now,"cancelled",42,9,0,""),new(now-61*86400,"expired",42,200,0,"")
            };
            var trader=new Ledger(db.Snapshot(faction),entries:outcomes);
            var log=new List<Store.Entry> {
                new(now-100,"posted",0,0,0,"11",1),
                new(now-90,"listing",42,5,500,"auction=11 house=Faction seconds=300",2),
                new(now-80,"sale",42,2,190,"fee=10",3),
                new(now-75,"collected",0,0,200,"receipt=3",4),
                new(now-70,"missing",42,0,0,"auction=11",5),
                new(now-60,"listing",42,5,500,"auction=12 house=Faction",6),
                new(now-50,"sale",42,3,285,"fee=15",7),
                new(now-40,"cancel",0,0,0,"12",8),
                new(now-30,"cancelled",42,5,0,"",9),
                new(now-20,"returned",0,0,0,"receipt=9",10),
                new(now-10,"listing",42,5,450,"auction=13 house=Faction",11),
                new(now-1,"ah-sold",42,5,450,"auction=13 house=Faction",12),
                new(now-61*86400,"sale",42,100,100,"",13)
            };
            string report=trader.Auctions(log,42,0);
            Check(report.Contains("unresolved; possible partial sale") && report.Contains("collected") &&
                report.Contains("ambiguous") && report.Contains("returned") && report.Contains("possible relist of 12") &&
                report.Contains("AH sold") && report.Contains("Mail confirms 5 sold units") &&
                !trader.Auctions(log,99,0).Contains("auction 11"),"auction evidence, partial sales, relists, ambiguous mail and retention");
            var observed=trader.Plan("sellthrough");
            Check(observed.Contains("4 sold, 2 expired") && observed.Contains("9 cancelled") &&
                trader.LostDeposit(42)==6 && f.LostDeposit(42)==null,"sell-through excludes cancelled and expired history, rounds losses up");
            var history = new List<Store.Point> { new(now-90000,400,10),new(now-10,400,10) };
            Check(trader.Value(42,history,[]).Gain==f.Value(42,history,[]).Gain-60,
                "expected relisting loss reduces gain across ten units");
            var failed=new Ledger(db.Snapshot(faction),entries:Enumerable.Repeat(new Store.Entry(now,"expired",42,1,0,""),5));
            Check(failed.Value(42,history,[]).Quantity==0 && failed.LostDeposit(42)==null,"all-expired sample blocks flips");
            var limited = new Ledger("""
                GoblinLedger = {"H|1|Test|Realm|1|1000","M|1|11","B|1|10","A|1|1|100|10","A|2|1|500",
                "R|1|2|1|1|1","D|Faction|2|250|500|1000"}
                """);
            Check(limited.Plan().Contains("Sell 4 × Item #2") && limited.Plan("market").Contains("Sell 2 × Item #2"),
                "craft solver reserves deposit cash alongside purchases");
            string trip=f.Analytics(db,faction,false,"arbitrage","42",0);
            Check(trip.Contains("gain 0g 7s 0c") && trip.Contains("12s 75c") &&
                n.Analytics(db,neutral,false,"arbitrage","",0).Contains("0 positive spreads"),
                "optional trip uses destination cut and deposit, one affordable stack");
            var sparse = new Ledger(db.Snapshot(faction),entries:outcomes.Take(4)) { Gold=1054 };
            Check(sparse.LostDeposit(42)==null && sparse.Value(42,history,[]).Quantity==0,
                "sparse outcomes stay unknown and a whole stack must fit with deposits");
            var stale = new Ledger(db.Snapshot(faction).Replace($"M|{now-10}|",$"M|{now-4000}|"));
            Check(stale.Analytics(db,faction,false,"arbitrage","",0).Contains("under an hour"),
                "stale scan prevents a cross-house recommendation");
            Check(!f.Analytics(db,faction,false,"valuation","",0).Contains("Optional trip"),"ordinary flips stay local");
            if(tools)
            {
                using var a=new Advisor(temp.FullName);
                await a.Initialize();
                Check((await a.StartThread()).Length>0,"Codex app-server accepted analytics and research tools");
            }
            if (live)
            {
                using var a = new Advisor(temp.FullName);
                await a.Initialize();
                Check(await a.SignedIn(), "ChatGPT sign-in");
                Console.WriteLine(await a.Ask("Fictional demo. What should I do with my Firefin Snappers?", demo));
                Console.WriteLine(await a.Ask("What about zero spending?", demo));
            }
        }
        finally { temp.Delete(true); }
    }

    static void AnalyticsTests(Store db,string path)
    {
        static void Assert(bool pass,string name)
        {
            if(!pass) throw new Exception(name);
            Console.WriteLine("PASS "+name);
        }
        long now=Store.Now;
        string alt=path+".alt";
        string batch=System.Text.RegularExpressions.Regex.Replace(Ledger.Demo,@"M\|\d+\|4",$"M|{now}|4|3").Replace("}",$$"""
            "J|1|{{now-172800}}|2|6359,10,20000,2",
            "J|2|{{now-86400}}|2|6359,10,20000,2",
            "E|1|{{now-20}}|sale|6359|2|3800|invoice",
            "E|2|{{now-61*86400}}|sale|6359|2|3800|expired",
            }
            """);
        File.WriteAllText(alt,batch);
        db.Import(alt);
        File.SetLastWriteTimeUtc(alt,DateTime.UtcNow.AddSeconds(1));
        db.Import(alt);
        using var read=db.OpenReader();
        var points=read.Series(alt,6359,false);
        Assert(points.Count==3 && points[0].Quantity==20 && read.Series(path,6359,false).Count==1,"replay, recovery, character isolation");
        Assert(Ledger.MatchedSales([new(now,"sale",42,2,500,""),new(now-1,"purchase",42,3,-600,"")]).Contains("+0g 1s 0c"),"partial purchase lot and net proceeds");
        Assert(read.Entries(alt).Count==1,"expired event and duplicate invoice excluded");
        var l=new Ledger(Ledger.Demo.Replace("|4\"","|5\"").Replace("}","\"A|6359|200|999999\",}"));
        var signal=l.Value(6359,points,read.Entries(alt));
        Assert(signal.Quantity==1 && signal.Spend==1000 && signal.Gain>0,"expensive bulk supply excluded");
        Assert(l.Value(6359,points,[],now-100).Quantity==0,"insufficient post-patch evidence");
        Assert(l.Analytics(read,alt,false,"valuation","",0).Contains("Firefin"),"ranked opportunities");
        Assert(l.Analytics(read,alt,false,"recipes","",0).Contains("Fire Oil"),"recipe history");
        File.WriteAllText(alt,batch.Replace("J|1|","J|99|").Replace("20000,2","20000,1"));
        try { db.Import(alt); throw new InvalidOperationException("bad scan accepted"); }
        catch(InvalidDataException) {}
        Assert(read.Series(alt,6359,false).Count==3,"malformed journal rolled back");
        var chat=db.Create(alt,"Expired question");
        db.Save(chat,"You","Expired question",[4,5,6]);
        for(int i=0;i<9;i++) db.Save(chat,"You","Recent");
        db.Recall(chat);
        using(var con=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(Path.GetDirectoryName(path)!,"ledger.sqlite")};Pooling=False"))
        {
            con.Open();
            using var age=con.CreateCommand();
            age.CommandText="UPDATE messages SET at=1 WHERE body='Expired question'; UPDATE scans SET at=1 WHERE seq=1";
            age.ExecuteNonQuery();
        }
        db.Expire();
        Assert(db.Transcript(chat).All(m => m.Preview == null), "preview expires with message");
        Assert(!db.Recall(chat).Context().Contains("Expired") && db.Chats(alt).Single().Title=="Recent" &&
            db.Series(alt,6359,false).Count==2,"expired chats, cached highlights, titles and scan detail");
    }

    static void CheckJournal(string file)
    {
        var temp=Directory.CreateTempSubdirectory("GoblinJournal");
        try
        {
            using var db=new Store(temp.FullName);
            db.Import(file);
            var faction=file+"|Faction";
            var l=new Ledger(db.Snapshot(faction));
            string gear=l.Plan("gear");
            if (!gear.Contains("Level 28 Rogue") || !gear.Contains("Gear captured") ||
                !gear.Contains("Hands · #42 Gloves Agility 3") || l.Plan("inventory").Contains("Gloves Agility"))
                throw new Exception("Equipped gear import");
            Console.WriteLine("PASS Lua equipped gear through SQLite to market tool");
            if (!l.Plan("bank ore").Contains("8 unbound, 4 bound") || !l.Plan("bank 42").Contains("8 unbound") ||
                !l.Plan("bank cloth").Contains("No matching") || l.Bags.ContainsKey(42))
                throw new Exception("Bank import or isolation");
            Console.WriteLine("PASS Lua character bank through SQLite to market tool");
            if (!l.Vendor("42",0).Contains("gain 0g 2s 50c per stack"))
                throw new Exception("Vendor price import");
            Console.WriteLine("PASS Lua vendor prices through SQLite to vendor tool");
            if(db.Series(faction,42,false).Count!=2 || db.Entries(file).Count!=7 ||
                !l.Analytics(db,faction,false,"events","recipe",0).Contains("Standard inputs"))
                throw new Exception("Lua journal import");
            Console.WriteLine("PASS Lua to SQLite with two scans, seven records and recipe costs");
            string auctions=file+".auctions";
            if(File.Exists(auctions))
            {
                string copy=Path.Combine(temp.FullName,"auction-export");
                File.Copy(auctions,copy);
                auctions=copy;
                db.Import(auctions);
                db.TagAuction(auctions,90,"Ore five");
                File.SetLastWriteTimeUtc(auctions,DateTime.UtcNow.AddSeconds(1));
                db.Import(auctions);
                string report=new Ledger(db.Snapshot(auctions)).Analytics(db,auctions,false,"experiments","Ore five",0);
                if(!report.Contains("1 attempts, 5 known listed units") || !report.Contains("1 sold listings (5 units)") ||
                    !report.Contains("net 0g 19s 0c") || !report.Contains("collected") || !report.Contains("absent"))
                    throw new Exception(report);
                Console.WriteLine("PASS tagged Lua auction through SQLite, reimport, sale and pickup");
            }
        }
        finally { temp.Delete(true); }
    }
    static void Benchmark(string file)
    {
        var temp=Directory.CreateTempSubdirectory("GoblinBenchmark");
        try
        {
            var sw=System.Diagnostics.Stopwatch.StartNew();
            using var db=new Store(temp.FullName);
            db.Import(file);
            Console.WriteLine($"Real import {sw.ElapsedMilliseconds}ms, SQLite {new FileInfo(Path.Combine(temp.FullName,"ledger.sqlite")).Length} bytes");
            string path=Path.Combine(temp.FullName,"fixture");
            long now=Store.Now;
            string rows=string.Join(",",Enumerable.Range(1,60*96-1).Select(i=>$"\"J|{i}|{now-i*900}|2|6359,10,20000,2\""));
            File.WriteAllText(path,Ledger.Demo.Replace("}",rows+"}"));
            sw.Restart();
            db.Import(path);
            Console.WriteLine($"60-day fixture {db.Series(path,6359,false).Count} observations in {sw.ElapsedMilliseconds}ms");
        }
        finally { temp.Delete(true); }
    }
}
