using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GoblinGPT;

// Capture only small edge rectangles of the Forever client. No full screenshots.
internal sealed class LinkCapture(bool probe=false) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Size,Width,Height;
        public ushort Planes,Bits;
        public int Compression,ImageSize,X,Y,Used,Important;
    }
    [DllImport("user32")] static extern nint SetThreadDpiAwarenessContext(nint mode);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd,out Rect rect);
    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X,Y; }
    [DllImport("user32")] static extern bool ClientToScreen(nint hwnd,ref Point point);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc,ref BitmapInfo info,int usage,out nint bits,nint file,int offset);
    [DllImport("gdi32")] static extern bool BitBlt(nint dc,int x,int y,int w,int h,nint source,int sx,int sy,int op);
    [DllImport("gdi32")] static extern bool GdiFlush();
    internal readonly record struct Strip(int X,int Y,bool Vertical,int Parts=1)
    {
        public int Width => Vertical?6:384*Parts;
        public int Height => Vertical?384*Parts:6;
        public void Normalize(int[] source,Span<int> target)
        {
            for(int slot=0;slot<Parts;slot++)
            {
                var page=target.Slice(slot*Area,Area);
                if(!Vertical)
                {
                    for(int row=0;row<6;row++)
                        source.AsSpan(row*Width+slot*384,384).CopyTo(page.Slice(row*384));
                }
                else
                {
                    for(int y=0;y<384;y++)
                        for(int x=0;x<6;x++) page[x*384+y]=source[slot*Area+y*6+x];
                }
            }
        }
        // The high size byte gives the span minus one and this page's offset.
        public Strip? Expand(int slot,byte descriptor,int w,int h)
        {
            int offset=descriptor&15,count=1+(descriptor>>4);
            if(offset>=count) return null;
            int delta=(slot-offset)*384;
            var result=new Strip(Vertical?X:X+delta,Vertical?Y+delta:Y,Vertical,count);
            return result.X>=0 && result.Y>=0 && result.X+result.Width<=w && result.Y+result.Height<=h ? result:null;
        }
    }
    internal static IEnumerable<Strip> Positions(int w,int h)
    {
        foreach(int depth in new[]{0,6,12})
        {
            foreach(int x in new[]{0,(w-384)/2,w-384,w/2-384})
            {
                if(x<0) continue;
                yield return new(x,depth,false);
                yield return new(x,h-6-depth,false);
            }
            foreach(int y in new[]{0,(h-384)/2,h-384,18,h-402,h/2-384})
            {
                if(y<0 || y+384>h) continue;
                yield return new(depth,y,true);
                yield return new(w-6-depth,y,true);
            }
        }
    }

    const int Area=384*6;
    readonly int[] pixels=new int[Area*3],raw=new int[Area*16],sample=new int[Area*16];
    readonly int[][] pages=[new int[Area*16],new int[Area*16],new int[Area*16]];
    readonly int[] counts=new int[3];
    readonly LinkDecoder decoder=new();
    readonly Strip?[] locked=new Strip?[3];
    Strip[] positions=[];
    int width,height,cursor;
    bool marketActive,ownedActive;
    internal OwnedSnapshot? Owned { get; private set; }
    internal static int CheckOwned()
    {
        using var capture=new LinkCapture();
        var window=FindWindow();
        if(window==0) { Console.WriteLine("No Forever window."); return 1; }
        bool inventory=false,advertised=false,located=false;
        long end=Environment.TickCount64+90000;
        while(Environment.TickCount64<end)
        {
            capture.ReadLive(window);
            if(!inventory && capture.counts[0]>0)
            {
                inventory=true;
                Console.WriteLine("Inventory visible.");
            }
            if(!advertised && capture.ownedActive)
            {
                advertised=true;
                Console.WriteLine("Inventory advertises personal auctions.");
            }
            if(!located && capture.counts[2]>0)
            {
                located=true;
                Console.WriteLine($"Auction strip {capture.locked[2]}");
            }
            if(capture.Owned is OwnedSnapshot list)
            {
                Console.WriteLine($"Verified {list.House} snapshot at {list.Captured}, {list.Rows.Count} rows, {list.AuctionCount} auction IDs.");
                return 0;
            }
            Thread.Sleep(25);
        }
        Console.WriteLine("No complete personal auction snapshot in 90 seconds.");
        return 1;
    }
    readonly MarketReceiver market=new();
    internal int MarketProgress => marketActive?market.Percent:-1;
    internal MarketScan? Completed { get; private set; }
    long nextSearch;
    nint memory,original;
    readonly nint[] bitmaps=new nint[32],bits=new nint[32];
    public void Dispose()
    {
        if(original!=0) SelectObject(memory,original);
        foreach(var bitmap in bitmaps) if(bitmap!=0) DeleteObject(bitmap);
        if(memory!=0) DeleteDC(memory);
    }
    // Copy just one candidate rectangle. Both orientations decode in row order.
    int Read(nint dc,Point origin,Strip strip,out Strip span)
    {
        span=strip;
        int k=(strip.Parts-1)*2+(strip.Vertical?1:0);
        if(bitmaps[k]==0)
        {
            BitmapInfo info=new(){Size=40,Width=strip.Width,Height=-strip.Height,Planes=1,Bits=32};
            bitmaps[k]=CreateDIBSection(dc,ref info,0,out bits[k],0,0);
            if(bitmaps[k]==0) return -1;
        }
        var old=SelectObject(memory,bitmaps[k]);
        if(old==0) return -1;
        if(original==0) original=old;
        if(!BitBlt(memory,0,0,strip.Width,strip.Height,dc,origin.X+strip.X,origin.Y+strip.Y,0x00CC0020)) return -1;
        GdiFlush();
        Marshal.Copy(bits[k],raw,0,Area*strip.Parts);
        strip.Normalize(raw,sample);
        Span<byte> frame=stackalloc byte[96];
        for(int slot=0;slot<strip.Parts;slot++)
        {
            if(!LinkDecoder.ReadFrame(sample.AsSpan(slot*Area,Area),frame)) continue;
            int lane=Lane(frame[3]);
            if(probe && lane>0) return lane;
            if(lane!=0)
            {
                if(probe) continue;
                lane=frame[3] switch { 4 or 5=>1, 6=>2, _=>-1 };
                if(lane<0) continue;
            }
            if(strip.Expand(slot,frame[11],width,height) is not Strip actual) continue;
            span=actual;
            if(lane==0)
            {
                marketActive=(frame[3]&128)!=0;
                ownedActive=(frame[3]&64)!=0;
            }
            return lane;
        }
        return -1;
    }
    void Accept(int lane,Strip read,Strip span)
    {
        locked[lane]=span;
        Array.Copy(sample,0,pixels,lane*Area,Area);
        if(probe && lane!=0) return;
        // During discovery only one segment was captured. The next tick
        // reads the whole advertised rectangle in a single BitBlt.
        counts[lane]=read.Parts;
        Array.Copy(sample,pages[lane],read.Parts*Area);
    }
    internal static int Identify(ReadOnlySpan<int> sample)
    {
        Span<byte> frame=stackalloc byte[96];
        if(!LinkDecoder.ReadFrame(sample,frame)) return -1;
        return Lane(frame[3]);
    }
    static int Lane(byte kind) => kind switch { _ when (kind&63) is >=1 and <=3=>0, 241=>1, 242=>2, _=>-1 };
    internal LinkData? ReadLive(nint hwnd)
    {
        Completed=null;
        Owned=null;
        var frame=CapturePixels(hwnd);
        if(frame==null) return null;
        if(marketActive)
            for(int i=0;i<counts[1];i++)
                Completed??=market.Read(pages[1].AsSpan(i*Area,Area));
        if(!ownedActive) decoder.ResetOwned();
        else for(int i=0;i<counts[2];i++)
            Owned??=decoder.ReadOwned(pages[2].AsSpan(i*Area,Area));
        return DecodeInventory();
    }
    internal LinkData? DecodeInventory()
    {
        LinkData? result=null;
        for(int i=0;i<counts[0];i++)
            result=decoder.Read(pages[0].AsSpan(i*Area,Area))??result;
        return result;
    }
    internal const int Left=0, Top=0;
    public LinkData? Capture(nint hwnd) => CapturePixels(hwnd)!=null ? DecodeInventory() : null;
    internal int[]? CapturePixels(nint hwnd)
    {
        if(hwnd==0 || IsIconic(hwnd)) return null;
        nint old=SetThreadDpiAwarenessContext(-4);
        nint dc=0;
        try
        {
            if(!GetClientRect(hwnd,out var r) || r.Right<384 || r.Bottom<384) return null;
            if(width!=r.Right || height!=r.Bottom)
            {
                width=r.Right;
                height=r.Bottom;
                positions=Positions(width,height).ToArray();
                Array.Clear(locked);
                cursor=0;
                nextSearch=0;
            }
            Point pos=default;
            if(!ClientToScreen(hwnd,ref pos)) return null;
            dc=GetDC(0);
            if(dc==0) return null;
            if(memory==0) memory=CreateCompatibleDC(dc);
            if(memory==0) return null;
            Array.Clear(counts);
            Array.Clear(pixels);
            int missing=0;
            bool Active(int i) => probe || i==0 || (i==1 ? marketActive : ownedActive);
            int lanes=0;
            for(int i=0;i<3;i++)
            {
                if(!Active(i)) continue;
                lanes++;
                // Read every complete bottom page on first acquisition, even if
                // an overlay hides the first one. Keep discovery for older addons.
                if(!probe && i==1 && locked[i]==null)
                    locked[i]=new Strip(0,height-6,false,Math.Min(16,width/384));
                if(locked[i] is Strip s && Read(dc,pos,s,out var span)==i)
                    Accept(i,s,span);
                else
                {
                    locked[i]=null;
                    missing++;
                }
            }
            // Spread discovery over several ticks and back off when the UI is hidden.
            if(missing>0 && Environment.TickCount64>=nextSearch)
            {
                for(int n=0;n<3 && missing>0;n++)
                {
                    var s=positions[cursor++];
                    int lane=Read(dc,pos,s,out var span);
                    if(lane>=0 && Active(lane) && locked[lane]==null)
                    {
                        Accept(lane,s,span);
                        missing--;
                    }
                    if(cursor==positions.Length)
                    {
                        cursor=0;
                        nextSearch=Environment.TickCount64+500;
                        break;
                    }
                }
            }
            return missing==lanes?null:pixels;
        }
        finally
        {
            if(dc!=0) ReleaseDC(0,dc);
            if(old!=0) SetThreadDpiAwarenessContext(old);
        }
    }
    public static nint FindWindow()
    {
        nint handle=0;
        foreach(var process in Process.GetProcessesByName("Wow"))
        {
            using(process)
            {
                try
                {
                    if(process.MainModule?.FileName.Contains(@"\_forever_\",StringComparison.OrdinalIgnoreCase)==true)
                        handle=process.MainWindowHandle;
                }
                catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException) {}
            }
        }
        return handle;
    }
}

public partial class MainWindow
{
    readonly CancellationTokenSource stopLink=new();
    readonly LinkData?[] latest=new LinkData?[4];
    long lastLink;
    string? liveSource;
    // Auto follows a known character only. Never redirect a manually pinned chat.
    string? FindLiveSource(string character)
    {
        string? match=null;
        foreach(string candidate in sources)
        {
            if(candidate=="demo") continue;
            var folder=Directory.GetParent(Store.FileSource(candidate))?.Parent;
            if(folder?.Parent==null) continue;
            if(string.Equals(folder.Name+" · "+folder.Parent.Name,character,StringComparison.OrdinalIgnoreCase) ||
                character==folder.Name.Split('-')[0]+" · ")
            {
                if(match!=null && Store.FileSource(match)!=Store.FileSource(candidate)) return null;
                match??=candidate;
            }
        }
        return match;
    }
    string LinkStatus => lastLink==0 ? "" :
        Environment.TickCount64-lastLink<5000 ? " · Live bags" : " · Link paused";
    async Task ReadLink(CancellationToken token)
    {
        using var capture=new LinkCapture();
        nint hwnd=0;
        long check=0;
        try
        {
            while(!token.IsCancellationRequested)
            {
                if(Environment.TickCount64>=check)
                {
                    hwnd=LinkCapture.FindWindow();
                    check=Environment.TickCount64+3000;
                }
                var data=capture.ReadLive(hwnd);
                var scan=capture.Completed;
                var owned=capture.Owned;
                int progress=capture.MarketProgress;
                if(data!=null || owned!=null || scan!=null || progress!=marketPercent)
                    await Dispatcher.InvokeAsync(()=>{
                        if(progress<0 && marketPercent is >=0 and <100)
                            Note.Text="Incomplete market. Previous prices retained. Clear the bottom 6 pixels of WoW and the inventory bar, then use /goblin link market to resend.";
                        if(progress!=marketPercent) UpdateMarketProgress(progress);
                        if(data!=null) ReceiveLink(data);
                        if(owned!=null) ReceiveOwned(owned);
                        if(scan!=null) { pendingMarket=scan; ApplyMarket(); }
                    },System.Windows.Threading.DispatcherPriority.Background,token);
                await Task.Delay(hwnd==0?1500:progress>=0?15:30,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) {}
    }
    volatile int marketPercent=-1;
    MarketScan? pendingMarket;
    void ApplyMarket()
    {
        if(closed || busy || adjusted || pendingMarket is not MarketScan scan) return;
        pendingMarket=null;
        string? match=FindLiveSource(scan.Character);
        if(match==null) { Note.Text="Market needs a known character. Use /reload to sync."; return; }
        string path=Store.FileSource(match),target=path+"|"+scan.House;
        try
        {
            bool added=db.SaveMarket(path,scan);
            if(added)
            {
                updating=true;
                try
                {
                    string selectedSource=Characters.SelectedIndex>0?source:"";
                    sources=db.Sources();
                    PopulateCharacters(selectedSource);
                    if(selectedSource=="" && playing) liveSource=target;
                }
                finally { updating=false; }
                if(source==target || source!=SelectedSource) LoadSnapshot();
            }
            Note.Text=$"{scan.House} market \u00b7 {scan.Count:N0} listings \u00b7 "+(added?"received via GoblinLink":"already synced or newer scan saved");
        }
        catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidDataException or OverflowException)
        { Note.Text="Market import failed. Use /reload to sync."; }
    }
    void ReceiveLink(LinkData data)
    {
        if(closed) return;
        if(data.Character.EndsWith(" · ",StringComparison.Ordinal) && FindLiveSource(data.Character)==null) return;
        if(data.Kind==1 && !busy && !adjusted && playing && Characters.SelectedIndex==0 &&
            ledger.Character!=data.Character && FindLiveSource(data.Character) is string match && match!=source)
        {
            liveSource=match;
            LoadSnapshot();
        }
        if(source=="demo" || ledger.Character!=data.Character) return;
        latest[data.Kind]=data;
        if(busy || adjusted) return;
        if(data.Kind==1) lastLink=Environment.TickCount64;
        if(!ledger.ApplyLink(data)) return;
        RefreshMaterials(items.ElementAtOrDefault(Items.SelectedIndex));
        UpdateStatus();
        UpdateScanAge();
    }
}
