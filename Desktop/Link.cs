using System.Buffers.Binary;
using System.Text;

namespace GoblinGPT;

internal record LinkSlot(int Bag,int Slot,int Item,long Count,bool Bound);
internal record LinkData(int Kind,string Character,long Stamp,long Gold,List<LinkSlot> Slots,Dictionary<int,string> Names)
{
    public static LinkData Parse(int kind,byte[] data)
    {
        using var r=new BinaryReader(new MemoryStream(data),new UTF8Encoding(false,true));
        int Number(int max=int.MaxValue)
        {
            int n=r.Read7BitEncodedInt();
            return n>=0 && n<=max ? n : throw new InvalidDataException();
        }
        string Text(bool allowEmpty=false)
        {
            int size=Number(2048);
            var b=r.ReadBytes(size);
            if(b.Length!=size || (!allowEmpty && size==0)) throw new InvalidDataException();
            var s=new UTF8Encoding(false,true).GetString(b);
            if(s.Any(char.IsControl)) throw new InvalidDataException();
            return s;
        }
        string character=Text()+" · "+Text(true);
        List<LinkSlot> slots=[];
        Dictionary<int,string> names=[];
        if(kind==3)
        {
            while(r.BaseStream.Position<data.Length) names.Add(Number(),Text());
            return new(kind,character,0,0,slots,names);
        }
        long stamp=r.Read7BitEncodedInt64(), gold=r.Read7BitEncodedInt64();
        if(stamp<=0 || stamp>Store.Now+300 || gold<0) throw new InvalidDataException();
        HashSet<int> bags=[];
        while(r.BaseStream.Position<data.Length)
        {
            int bag=Number(65535)-128, count=Number(65535);
            if(!bags.Add(bag)) throw new InvalidDataException();
            for(int i=1;i<=count;i++)
            {
                int id=Number();
                long q=id==0 ? 0 : r.Read7BitEncodedInt64();
                if(id!=0 && (q<2 || q/2>int.MaxValue)) throw new InvalidDataException();
                slots.Add(new(bag,i,id,q/2,(q&1)!=0));
            }
        }
        if(slots.Count==0 || (kind==1 && !bags.Contains(0))) throw new InvalidDataException();
        return new(kind,character,stamp,gold,slots,names);
    }
}

internal sealed class LinkDecoder
{
    sealed class Batch<T>(uint sum,int size) where T:class
    {
        public readonly uint Sum=sum;
        public readonly byte[] Bytes=new byte[size];
        public readonly HashSet<int> Pages=[];
        public T? Result;
    }
    readonly Batch<LinkData>?[] batches=new Batch<LinkData>?[4];
    Batch<OwnedSnapshot>? owned;
    internal static uint Check(ReadOnlySpan<byte> bytes)
    {
        uint a=1,b=0;
        foreach(byte v in bytes) { a=(a+v)%65521; b=(b+a)%65521; }
        return a|(b<<16);
    }

    // Sample cell centers from a top-down 384 x 6 BGRA capture.
    internal static bool ReadFrame(ReadOnlySpan<int> pixels,Span<byte> frame)
    {
        for(int i=0;i<256;i+=8)
        {
            int value=0;
            for(int j=i;j<i+8;j++)
            {
                int p=pixels[(j/128*3+1)*384+j%128*3+1];
                value=(value<<3)|((p>>21)&4)|((p>>14)&2)|((p>>7)&1);
            }
            int offset=i/8*3;
            frame[offset]=(byte)(value>>16);
            frame[offset+1]=(byte)((value>>8)&255);
            frame[offset+2]=(byte)(value&255);
            if(i==0 && !frame[..3].SequenceEqual("GL1"u8)) return false;
        }
        return Check(frame[..92])==BinaryPrimitives.ReadUInt32LittleEndian(frame[92..]);
    }

    public LinkData? Read(ReadOnlySpan<int> pixels)
    {
        Span<byte> frame=stackalloc byte[96];
        if(!ReadFrame(pixels,frame)) return null;
        int kind=frame[3]&63;
        if(kind is <1 or >3) return null;
        return Assemble(frame,ref batches[kind],bytes=>LinkData.Parse(kind,bytes));
    }
    internal OwnedSnapshot? ReadOwned(ReadOnlySpan<int> pixels)
    {
        Span<byte> frame=stackalloc byte[96];
        if(!ReadFrame(pixels,frame) || frame[3]!=6) return null;
        return Assemble(frame,ref owned,OwnedSnapshot.Parse);
    }
    internal void ResetOwned() => owned=null;
    static T? Assemble<T>(ReadOnlySpan<byte> frame,ref Batch<T>? batch,Func<byte[],T> parse) where T:class
    {
        uint sum=BinaryPrimitives.ReadUInt32LittleEndian(frame[4..]);
        int size=BinaryPrimitives.ReadInt32LittleEndian(frame[8..])&0xffffff;
        int index=BinaryPrimitives.ReadUInt16LittleEndian(frame[12..]);
        if(size<=index*78 || size>1048576) return null;
        var b=batch;
        if(b==null || b.Sum!=sum || b.Bytes.Length!=size) b=batch=new(sum,size);
        if(b.Result!=null) return b.Result;
        var payload=frame.Slice(14,Math.Min(78,size-index*78));
        var destination=b.Bytes.AsSpan(index*78,payload.Length);
        if(!b.Pages.Add(index))
        {
            if(!payload.SequenceEqual(destination)) batch=null;
            return null;
        }
        payload.CopyTo(destination);
        if(b.Pages.Count!=(size+77)/78) return null;
        if(Check(b.Bytes)==sum)
        {
            try { return b.Result=parse(b.Bytes); }
            catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException or FormatException) {}
        }
        batch=null;
        return null;
    }
}

sealed partial class Ledger
{
    readonly LinkData?[] link=new LinkData?[4];
    public bool ApplyLink(LinkData data)
    {
        if(data.Character!=Character || ReferenceEquals(link[data.Kind],data)) return false;
        if(data.Kind==3)
        {
            foreach(var (id,name) in data.Names) names[id]=name;
        }
        else
        {
            var date=DateTimeOffset.FromUnixTimeSeconds(data.Stamp).LocalDateTime;
            if(data.Kind==1)
            {
                if(date<bagTime) return false;
                Bags.Clear(); bound.Clear();
                foreach(var s in data.Slots.Where(s=>s.Item!=0))
                {
                    var dest=s.Bound?bound:Bags;
                    dest[s.Item]=dest.GetValueOrDefault(s.Item)+s.Count;
                }
                Gold=data.Gold;
                bagTime=date;
            }
            else
            {
                if(date<bankTime) return false;
                bank.Clear();
                foreach(var s in data.Slots.Where(s=>s.Item!=0))
                {
                    var q=bank.GetValueOrDefault(s.Item);
                    bank[s.Item]=s.Bound?(q.Unbound,q.Bound+s.Count):(q.Unbound+s.Count,q.Bound);
                }
                bankTime=date;
            }
        }
        link[data.Kind]=data;
        return true;
    }
    string SlotReport(int kind) => link[kind] is not LinkData data ? "No complete slot capture yet." :
        string.Join("\n",data.Slots.Select(s=>$"{s.Bag}/{s.Slot}: "+(s.Item==0?"empty":
            $"{Label(s.Item)} (#{s.Item}) x{s.Count}"+(s.Bound?" bound":""))));
}
