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
            if (args.Length > 0 && args[0] == "--test")
            {
                Test(args.Contains("--live"),args.Contains("--tools")).GetAwaiter().GetResult();
                if(args.Contains("--research"))
                {
                    string research=Forever.Search("").GetAwaiter().GetResult();
                    if(!research.Contains("https://us.forums.blizzard.com/en/wow/t/")) throw new Exception(research);
                    Console.WriteLine("PASS Blizzard Forever search with source links");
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
        Check(empty.Plan("prices Firefin").Contains("stack of 4"), "auction lookup");
        Check(empty.Plan("market", 4000).Contains("Craft 2 × Fire Oil") && !empty.Plan("market", 3999).Contains("Buy "), "purchased materials and stack budget");
        Check(!demo.Plan("market", 0).Contains("Craft ") && demo.Plan("combined", 0).Contains("Craft "), "inventory mode isolation");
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
            var l=new Ledger(db.Snapshot(file));
            if(db.Series(file,42,false).Count!=2 || db.Entries(file).Count!=7 ||
                !l.Analytics(db,file,false,"events","recipe",0).Contains("Standard inputs"))
                throw new Exception("Lua journal import");
            Console.WriteLine("PASS Lua to SQLite with two scans, seven records and recipe costs");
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
