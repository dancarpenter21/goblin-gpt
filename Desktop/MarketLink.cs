using System.Buffers.Binary;
using System.Text;

namespace GoblinGPT;

internal record MarketScan(string Character,string House,long Sequence,long Stamp,int Count,
    List<(int Item,int Size,long Buy,int Copies)> Offers)
{
    public static MarketScan Parse(byte[] data)
    {
        using var r=new BinaryReader(new MemoryStream(data),new UTF8Encoding(false,true));
        int Positive()
        {
            int value=r.Read7BitEncodedInt();
            return value>0 ? value : throw new InvalidDataException();
        }
        string Text()
        {
            int n=r.Read7BitEncodedInt();
            if(n is <0 or >512) throw new InvalidDataException();
            var bytes=r.ReadBytes(n);
            if(bytes.Length!=n) throw new EndOfStreamException();
            return new UTF8Encoding(false,true).GetString(bytes);
        }
        string player=Text(),character=player+" \u00b7 "+Text();
        long seq=Positive(),stamp=r.Read7BitEncodedInt64();
        int total=Positive();
        string house=Text();
        if(player.Length==0 || house is not ("Neutral" or "Faction") || stamp<=0 || stamp>Store.Now+300)
            throw new InvalidDataException();
        MarketScan result=new(character,house,seq,stamp,total,[]);
        int item=0,remaining=total;
        while(r.BaseStream.Position<data.Length)
        {
            item+=Positive();
            long buy=0;
            for(int n=Positive();n>0;n--)
            {
                long delta=r.Read7BitEncodedInt64();
                buy+=delta;
                int packed=Positive(),size=packed/2,copies=(packed&1)==0?1:Positive();
                if(delta<0 || size==0 || buy<=0 || buy>long.MaxValue/size || copies>remaining)
                    throw new InvalidDataException();
                remaining-=copies;
                result.Offers.Add((item,size,buy,copies));
            }
        }
        if(remaining!=0) throw new InvalidDataException();
        return result;
    }
}

internal sealed class MarketReceiver
{
    uint checksum;
    int length,received;
    byte[] bytes=[];
    bool[] present=[];
    byte[]?[] parity=[];
    public int Percent => present.Length==0?0:received*100/present.Length;
    public MarketScan? Read(ReadOnlySpan<int> pixels)
    {
        Span<byte> f=stackalloc byte[96];
        if(!LinkDecoder.ReadFrame(pixels,f) || f[3] is not (4 or 5)) return null;
        uint sum=BinaryPrimitives.ReadUInt32LittleEndian(f[4..]);
        int size=BinaryPrimitives.ReadInt32LittleEndian(f[8..])&0xffffff;
        int index=BinaryPrimitives.ReadUInt16LittleEndian(f[12..]);
        if(size is <=0 or >65536*78) return null;
        int pages=(size+77)/78;
        int group=f[3]==5?index:index/128*16+index%16;
        if(group/16*128+group%16>=pages || (f[3]==4 && index>=pages)) return null;
        if(checksum!=sum || length!=size)
        {
            checksum=sum;
            length=size;
            received=0;
            bytes=new byte[pages*78];
            present=new bool[pages];
            parity=new byte[]?[(pages+127)/128*16];
        }
        if(received==pages) return null;
        if(f[3]==5) parity[group]??=f[14..92].ToArray();
        else if(!present[index])
        {
            f[14..92].CopyTo(bytes.AsSpan(index*78));
            present[index]=true;
            received++;
        }
        if(parity[group] is byte[] recovery) Repair(group,recovery);
        if(received!=pages) return null;
        if(LinkDecoder.Check(bytes.AsSpan(0,length))!=checksum) { length=0; return null; }
        try { return MarketScan.Parse(bytes[..length]); }
        catch(Exception ex) when(ex is IOException or InvalidDataException or FormatException or ArgumentException or OverflowException)
        { length=0; return null; }
    }
    void Repair(int group,byte[] recovery)
    {
        int start=group/16*128+group%16,missing=-1;
        int end=Math.Min(start+128,present.Length);
        for(int i=start;i<end;i+=16)
            if(!present[i])
            {
                if(missing>=0) return;
                missing=i;
            }
        if(missing<0) return;
        for(int j=0;j<78;j++)
        {
            int value=recovery[j];
            for(int i=start;i<end;i+=16) if(i!=missing) value-=bytes[i*78+j];
            bytes[missing*78+j]=(byte)(value&255);
        }
        present[missing]=true;
        received++;
    }
}

sealed partial class Store
{
    internal bool SaveMarket(string path,MarketScan scan)
    {
        if(scan.Stamp<Cutoff) return false;
        string source=MarketSource(FileSource(path),scan.House);
        using var tx=db.BeginTransaction();
        using var newer=Command("SELECT 1 FROM scans WHERE source=$0 AND (at>$1 OR (at=$1 AND seq>=$2)) LIMIT 1",
            source,scan.Stamp,scan.Sequence);
        if(newer.ExecuteScalar()!=null) return false;
        SaveScan(source,scan.Sequence,scan.Stamp,scan.Count,scan.Offers);
        tx.Commit();
        return true;
    }
}
