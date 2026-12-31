using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace GoblinGPT;

internal record OwnedRow(long Id,int Item,int Quantity,string State,long? Price,int Basis,long? Deposit,long? Seconds);
internal record OwnedSnapshot(string Character,string House,long At,int Sequence,List<OwnedRow> Rows)
{
    internal static OwnedSnapshot Parse(byte[] bytes)
    {
        var utf8=new UTF8Encoding(false,true);
        using var r=new BinaryReader(new MemoryStream(bytes),utf8);
        long Number(long max=9007199254740991)
        {
            long n=r.Read7BitEncodedInt64();
            return n>=0 && n<=max ? n : throw new InvalidDataException();
        }
        long? Optional()
        {
            long n=Number();
            return n>0 ? n-1 : null;
        }
        string Text(bool empty=false)
        {
            int size=(int)Number(2048);
            var b=r.ReadBytes(size);
            var s=utf8.GetString(b);
            if(b.Length!=size || (!empty && size==0) || s.Any(char.IsControl)) throw new InvalidDataException();
            return s;
        }
        string character=Text()+" · "+Text(true),house=Text();
        long at=Number(Store.Now+300);
        int sequence=(int)Number(int.MaxValue),count=(int)Number(20000);
        if(at==0 || sequence==0 || house is not ("Faction" or "Neutral")) throw new InvalidDataException();
        List<OwnedRow> rows=[];
        Dictionary<long,int> itemsByAuction=[];
        for(int i=0;i<count;i++)
        {
            long id=Number();
            int item=(int)Number(int.MaxValue),quantity=(int)Number(int.MaxValue);
            string state=Text();
            long? price=Optional();
            int basis=(int)Number(2);
            if(id==0 || item==0 || quantity==0 || (basis==0)!=(price==null) ||
                (itemsByAuction.TryGetValue(id,out var priorItem) && priorItem!=item) ||
                state is not ("listing" or "ah-sold" or "ah-expired" or "ah-cancelled" or "ah-unknown"))
                throw new InvalidDataException();
            itemsByAuction[id]=item;
            rows.Add(new(id,item,quantity,state,price,basis,Optional(),Optional()));
        }
        if(r.BaseStream.Position!=bytes.Length) throw new InvalidDataException();
        return new(character,house,at,sequence,rows);
    }

    internal bool NewerThan(OwnedSnapshot prior) => At>prior.At || (At==prior.At && Sequence>prior.Sequence);
    internal int AuctionCount => Rows.Select(row=>row.Id).Distinct().Count();
    internal string Captured => DateTimeOffset.FromUnixTimeSeconds(At).LocalDateTime.ToString("g");
}

public partial class MainWindow
{
    readonly Dictionary<string,OwnedSnapshot> ownedLists=[];
    void ReceiveOwned(OwnedSnapshot snapshot)
    {
        if(closed) return;
        string? match=FindLiveSource(snapshot.Character);
        if(match==null)
        {
            Note.Text="Personal auctions need a known character. Use /reload to sync.";
            return;
        }
        string key=Store.FileSource(match)+"|"+snapshot.House;
        if(ownedLists.TryGetValue(key,out var prior) && !snapshot.NewerThan(prior)) return;
        ownedLists[key]=snapshot;
        RefreshOwned();
    }
    OwnedSnapshot? SelectedOwned()
    {
        if(Store.House(source)!="Unknown") return ownedLists.GetValueOrDefault(source);
        return ownedLists.Where(pair=>Store.FileSource(pair.Key)==source).Select(pair=>pair.Value)
            .OrderByDescending(s=>s.At).ThenByDescending(s=>s.Sequence).FirstOrDefault();
    }
    void RefreshOwned()
    {
        var list=SelectedOwned();
        OwnedButton.Visibility=list!=null ? Visibility.Visible : Visibility.Collapsed;
        if(list!=null) OwnedButton.Content=$"My {list.House} auctions ({list.AuctionCount}) · {list.Captured}";
    }
    void ShowOwned(object sender,RoutedEventArgs e)
    {
        if(SelectedOwned() is not OwnedSnapshot list) return;
        var grid=new DataGrid {
            IsReadOnly=true,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,
            ItemsSource=list.Rows.Select(row=>new {
                Auction=row.Id,Item=ledger.Label(row.Item),Qty=row.Quantity,
                Status=row.State=="listing" ? "Listed" : row.State[3..],
                Price=row.Price is long price ? Ledger.Money(price) : "Unknown",
                Basis=row.Basis switch { 1=>"Buyout",2=>"Unit",_=>"Unknown" },
                Deposit=row.Deposit is long deposit ? Ledger.Money(deposit) : "Unknown",
                SecondsLeft=row.Seconds
            }).ToList()
        };
        new Window {
            Owner=this,Width=850,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Title=$"{ledger.Character} · {list.House} · {list.AuctionCount} auctions in {list.Rows.Count} rows at {list.Captured}",
            Content=list.Rows.Count==0 ? new TextBlock { Text="No owned auctions at capture time.",Margin=new Thickness(20) } : grid
        }.Show();
    }
}
