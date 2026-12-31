using System.Buffers.Binary;

namespace GoblinGPT;

internal sealed class LinkProbe
{
    const int Area=384*6;
    readonly HashSet<int>[] seen=[[],[]];
    readonly LinkDecoder decoder=new();
    bool bags;
    void Sample(int[] pixels)
    {
        Span<byte> frame=stackalloc byte[96];
        int valid=0;
        for(int lane=1;lane<=2;lane++)
        {
            if(!LinkDecoder.ReadFrame(pixels.AsSpan(lane*Area,Area),frame) || frame[3]!=240+lane) continue;
            int index=BinaryPrimitives.ReadInt32LittleEndian(frame[4..]);
            if(index is <0 or >375 || frame[8..92].ContainsAnyExcept((byte)((index+lane*71)%256))) continue;
            seen[lane-1].Add(index);
            valid++;
        }
        if(valid==2 && decoder.Read(pixels) is {Kind:1}) bags=true;
    }
    int Report(int minimum)
    {
        bool pass=bags;
        Console.WriteLine($"Complete inventory received: {bags}");
        for(int i=0;i<2;i++)
        {
            var s=seen[i];
            int span=s.Count==0?0:s.Max()-s.Min()+1;
            Console.WriteLine($"Bar {i+2}: {s.Count} unique frames, {span-s.Count} internal gaps.");
            pass &= s.Count>=minimum && s.Count*100>=span*95;
        }
        Console.WriteLine(pass?"PASS three bars":"FAIL keep all three bars visible and retry.");
        return pass?0:1;
    }
    internal static int Live()
    {
        using var capture=new LinkCapture(probe:true);
        var hwnd=LinkCapture.FindWindow();
        if(hwnd==0) { Console.WriteLine("No Forever window."); return 1; }
        Console.WriteLine("Type /goblin link test in WoW now. Waiting up to 45 seconds.");
        var test=new LinkProbe();
        long end=Environment.TickCount64+45000;
        while(Environment.TickCount64<end)
        {
            if(capture.CapturePixels(hwnd) is int[] pixels)
            {
                test.Sample(pixels);
                if(capture.DecodeInventory() is {Kind:1}) test.bags=true;
            }
            if(test.bags && test.seen.All(s=>s.Count>=120)) break;
            Thread.Sleep(30);
        }
        return test.Report(120);
    }
    internal static int Replay(string path)
    {
        var test=new LinkProbe();
        int[] pixels=new int[Area*3];
        int[] raw=new int[Area];
        var positions=LinkCapture.Positions(2560,1440).ToArray();
        int tick=0;
        foreach(var cells in File.ReadAllBytes(path).Chunk(768))
        {
            for(int i=0;i<768;i++)
            {
                int c=cells[i];
                pixels[(i/128*3+1)*384+i%128*3+1]=
                    ((c&4)!=0?0xff0000:0)|((c&2)!=0?0xff00:0)|((c&1)!=0?0xff:0);
            }
            // Simulate each edge orientation and the capture reader's lane routing.
            for(int lane=0;lane<3;lane++)
            {
                var s=positions[(tick+lane*5)%positions.Length];
                var target=pixels.AsSpan(lane*Area,Area);
                for(int y=0;y<s.Height;y++)
                for(int x=0;x<s.Width;x++)
                    raw[y*s.Width+x]=target[s.Vertical?x*384+y:y*384+x];
                target.Clear();
                s.Normalize(raw,target);
                if(LinkCapture.Identify(target)!=lane) throw new Exception($"Wrong lane at {s}");
            }
            tick++;
            pixels[Area+400]^=0xffffff;
            int before=test.seen[0].Count;
            test.Sample(pixels);
            if(test.seen[0].Count!=before) throw new Exception("Accepted corrupted probe");
            pixels[Area+400]^=0xffffff;
            test.Sample(pixels);
        }
        return test.Report(300);
    }
}
