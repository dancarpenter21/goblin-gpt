namespace GoblinGPT;

internal static class MarketLinkTest
{
    // Replay physical Lua cells against the exact grouped scan that produced them.
    internal static int Replay(string path)
    {
        var journal=File.ReadAllText(path+".txt").Trim().Split('|');
        var expected=journal[4].Split(';').Order().ToArray();
        var frames=File.ReadAllBytes(path+".bin").Chunk(256).ToArray();
        var receiver=new MarketReceiver();
        MarketScan? scan=null;
        const int area=384*6;
        var covered=new MarketReceiver();
        MarketScan? second=null;
        int[] pixels=new int[area*16],raw=new int[area*16];
        Span<byte> packet=stackalloc byte[96];
        int parts=0;
        for(int i=0;i<frames.Length;i+=parts)
        {
            bool vertical=i%3==0;
            for(int slot=0;slot<Math.Max(1,parts);slot++)
            {
                var cells=frames[i+slot];
                var page=pixels.AsSpan(slot*area,area);
                for(int j=0;j<256;j++)
                {
                    int c=cells[j];
                    page[(j/128*3+1)*384+j%128*3+1]=((c&4)<<21)|((c&2)<<14)|((c&1)<<7);
                }
                if(!LinkDecoder.ReadFrame(page,packet)) throw new Exception("Damaged fixture");
                if(parts==0) parts=1+(packet[11]>>4);
                var candidate=new LinkCapture.Strip(vertical?0:slot*384,vertical?slot*384:0,vertical);
                if(candidate.Expand(0,packet[11],6144,6144)!=new LinkCapture.Strip(0,0,vertical,parts))
                    throw new Exception("Incorrect segment descriptor");
                for(int y=0;y<6;y++)
                for(int x=0;x<384;x++)
                    raw[vertical?slot*area+x*6+y:y*parts*384+slot*384+x]=page[y*384+x];
            }
            Array.Clear(pixels);
            new LinkCapture.Strip(0,0,vertical,parts).Normalize(raw,pixels);
            for(int slot=0;slot<parts;slot++)
            {
                var page=pixels.AsSpan(slot*area,area);
                // A persistent obstruction should not mask the same data on pass two.
                if(parts>1 && slot!=0) second??=covered.Read(page);
                if(i<frames.Length/3 && i/parts%32==0) page[400]^=0xffffff;
                if(receiver.Read(page) is MarketScan result)
                {
                    if(scan!=null || i>=frames.Length/2) throw new Exception("Recovery failed or repeated");
                    scan=result;
                }
            }
        }
        if(parts>1 && second==null) throw new Exception("Covered segment did not recover");
        if(scan==null || scan.Count!=int.Parse(journal[3]) || scan.Sequence!=long.Parse(journal[1]) ||
            scan.Stamp!=long.Parse(journal[2]) || scan.House!=journal[5] || scan.Character!="Demo \u00b7 Booty Bay" ||
            !expected.SequenceEqual(scan.Offers.Select(o=>$"{o.Item},{o.Size},{o.Buy},{o.Copies}").Order()))
            throw new Exception("Reconstructed market mismatch");
        var home=Directory.CreateTempSubdirectory("MarketReplay");
        try
        {
            using var store=new Store(home.FullName);
            string file=Path.Combine(home.FullName,"GoblinGPT.lua"),key=file+"|"+scan.House;
            File.WriteAllText(file,System.Text.RegularExpressions.Regex.Replace(Ledger.Demo,@"M\|\d+\|4",$"M|{scan.Stamp-10}|4|1|{scan.House}"));
            if(!store.Import(file) || !store.SaveMarket(file,scan) || store.SaveMarket(file,scan) ||
                store.SaveMarket(file,scan with {Stamp=scan.Stamp-1}) ||
                new Ledger(store.Snapshot(key)).ScanTime!=scan.Stamp) throw new Exception("History import failed");
            File.WriteAllText(file,Ledger.Demo.Replace("GoblinLedger = {","GoblinLedger = {\""+string.Join('|',journal)+"\","));
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(2));
            if(!store.Import(file) || store.Series(key,scan.Offers[0].Item,false).Count(p=>p.At==scan.Stamp)!=1)
                throw new Exception("Disk sync duplicated live market");
        }
        finally { home.Delete(true); }
        Console.WriteLine($"PASS {scan.Count:N0} listings, {expected.Length:N0} exact offers, {frames.Length/2/parts} updates per pass at {parts} pages per update, burst recovery and history deduplication");
        return 0;
    }
}
