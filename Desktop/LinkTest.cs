namespace GoblinGPT;

internal static class LinkTest
{
    internal static int CheckWindow()
    {
        using var capture=new LinkCapture();
        var window=LinkCapture.FindWindow();
        if(window==0) { Console.WriteLine("No Forever window."); return 1; }
        var end=Environment.TickCount64+12000;
        while(Environment.TickCount64<end)
        {
            if(capture.Capture(window) is LinkData {Kind:1} data)
            {
                Console.WriteLine($"Verified {data.Slots.Count} carried slots including special containers. Bank excluded.");
                foreach(var bag in data.Slots.GroupBy(s=>s.Bag))
                    Console.WriteLine($"Container {bag.Key}: {bag.Count(s=>s.Item!=0)}/{bag.Count()} occupied, {bag.Count(s=>s.Item==0)} empty.");
                return 0;
            }
            Thread.Sleep(30);
        }
        Console.WriteLine("No complete bag frame received. Keep the strip visible and check the addon.");
        return 1;
    }
    internal static void Owned(string path)
    {
        OwnedSnapshot Replay(string file)
        {
            LinkDecoder decoder=new();
            OwnedSnapshot? result=null;
            int[] pixels=new int[384*6];
            byte[] frame=new byte[96];
            string? bagCharacter=null;
            bool market=false;
            foreach(var pair in File.ReadAllBytes(file).Chunk(512).Reverse())
            for(int lane=0;lane<2;lane++)
            {
                for(int j=0;j<256;j++)
                {
                    int c=pair[lane*256+j];
                    pixels[(j/128*3+1)*384+j%128*3+1]=((c&4)<<21)|((c&2)<<14)|((c&1)<<7);
                }
                if(!LinkDecoder.ReadFrame(pixels,frame)) throw new Exception("Invalid test frame");
                if(lane==0)
                {
                    if((frame[3]&64)==0 || LinkCapture.Identify(pixels)!=0) throw new Exception("Missing auction flag");
                    market|=(frame[3]&128)!=0;
                    if(decoder.Read(pixels) is {Kind:1} bag) bagCharacter=bag.Character;
                    continue;
                }
                pixels[400]^=0xffffff;
                if(decoder.ReadOwned(pixels)!=null) throw new Exception("Accepted corrupt auction frame");
                pixels[400]^=0xffffff;
                result=decoder.ReadOwned(pixels)??result;
            }
            if(result==null || bagCharacter!=result.Character || (file==path && !market)) throw new Exception("Incomplete auction or bag transfer");
            return result;
        }
        var first=Replay(path);
        var repeat=Replay(path+".replay");
        var empty=Replay(path+".empty");
        if(first.Character!="Demo · Booty Bay" || first.House!="Faction" || first.Rows.Count!=50 ||
            first.AuctionCount!=49 || first.Rows[2]!=new OwnedRow(747038304,4603,10,"ah-sold",350,1,null,3399) ||
            first.Rows[6]!=new OwnedRow(747038304,4603,1,"ah-sold",35,1,null,3400) ||
            first.Rows[49]!=new OwnedRow(4000000050,42,50,"listing",10000000001,1,0,1200) ||
            first.Rows[1]!=new OwnedRow(2,43,2,"ah-unknown",null,0,null,null) ||
            !first.Rows.SequenceEqual(repeat.Rows) || repeat.NewerThan(first) ||
            empty.Rows.Count!=0 || !empty.NewerThan(first) || first.NewerThan(empty))
            throw new Exception("Owned snapshot mismatch");
        Console.WriteLine("PASS owned auctions, concurrent bags, reordered pages, corruption, replay and empty list");
    }

    internal static void Run(string path)
    {
        if(LinkData.Parse(3,[1,65,0]).Character!="A · ") throw new Exception("Empty Forever realm");
        var frames=File.ReadAllBytes(path).Chunk(256).ToList();
        foreach(int width in new[]{1024,1366,1920,2001,2560,3440,3840,5120})
        {
            var d=new LinkDecoder();
            var l=new Ledger(Ledger.Demo);
            int[] screen=new int[width*6],pixels=new int[384*6];
            int seen=0;
            foreach(var cells in frames.Skip(4).Reverse())
            {
                for(int y=0;y<6;y++)
                for(int x=0;x<384;x++)
                {
                    int c=cells[y/3*128+x/3];
                    screen[y*width+x]=((c&4)!=0?0xef0000:0x100000)|
                        ((c&2)!=0?0xef00:0x1000)|((c&1)!=0?0xef:0x10);
                }
                for(int y=0;y<6;y++) Array.Copy(screen,(y+LinkCapture.Top)*width+LinkCapture.Left,pixels,y*384,384);
                pixels[400]^=0xffffff;
                if(d.Read(pixels)!=null) throw new Exception("Accepted damaged frame");
                pixels[400]^=0xffffff;
                if(d.Read(pixels) is not LinkData data) continue;
                if(l.ApplyLink(data with {Character="Other"})) throw new Exception("Wrong character");
                if(l.ApplyLink(data)) seen++;
            }
            if(seen!=3 || l.Gold!=10000000001 || l.Bags.Count!=2 || l.Bags[int.MaxValue]!=420000 ||
                l.Bags[248696]!=222 || !l.Plan("slots").Contains("5/1: empty") ||
                !l.Plan("bank slots").Contains("-1/2: Item #248696 (#248696) x1 bound") ||
                !l.Plan("bank 248696").Contains("222 unbound, 6 bound") || l.Label(int.MaxValue)!="Test Ore")
                throw new Exception($"Strip decoding failed at {width}, updates {seen}");
        }
        Console.WriteLine("PASS top-left Lua strip to desktop across 8 widths, dropped/reordered/corrupt pages, slots, stacks, bank, names, identity");
    }
}
