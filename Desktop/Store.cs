using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
namespace GoblinGPT;

sealed partial class Store : IDisposable
{
    readonly SqliteConnection db;
    public Store(string home)
    {
        Directory.CreateDirectory(home);
        db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(home, "ledger.sqlite"), Pooling = false }.ToString());
        db.Open();
        using var init = Command("""
            CREATE TABLE IF NOT EXISTS snapshots(source TEXT,stamp INTEGER,data TEXT,PRIMARY KEY(source,stamp));
            CREATE TABLE IF NOT EXISTS history(source TEXT,speaker TEXT,message TEXT);
            """);
        init.ExecuteNonQuery();
        InitializeHistory();
        Expire();
    }
    SqliteCommand Command(string sql, params object[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + i, args[i]);
        return cmd;
    }
    public List<string> Sources()
    {
        using var cmd = Command("""
            WITH markets AS (
                SELECT source,max(at) AS latest,max(seq) AS seq FROM scans GROUP BY source
                UNION ALL SELECT source,0,0 FROM chats GROUP BY source
            )
            SELECT coalesce(m.source,s.source) AS market FROM snapshots s
            LEFT JOIN markets m ON m.source IN (s.source,s.source||'|Neutral',s.source||'|Faction')
            GROUP BY market ORDER BY max(s.stamp) DESC,max(m.latest) DESC,max(m.seq) DESC
            """);
        using var reader = cmd.ExecuteReader();
        List<string> list = [];
        while (reader.Read()) list.Add(reader.GetString(0));
        list.Add("demo");
        return list;
    }
    public string Snapshot(string source)
    {
        if (source == "demo") return Ledger.Demo;
        using var cmd = Command("SELECT data FROM snapshots WHERE source=$0 ORDER BY stamp DESC LIMIT 1", FileSource(source));
        string data = (string)cmd.ExecuteScalar()!;
        string house = House(source);
        data = Regex.Replace(data, @"""D\|(\w+)\|[^""]*""", m => m.Groups[1].Value == house ? m.Value : "");
        var stamp = Regex.Match(data, @"""M\|(?<at>\d+)\|\d+(?:\|(?<seq>\d+))?(?:\|(\w+))?""");
        if (stamp.Success && MarketSource(FileSource(source),stamp.Groups[1].Value)==source)
        {
            using var newer=Command("SELECT 1 FROM scans WHERE source=$0 AND (at>$1 OR (at=$1 AND seq>$2)) LIMIT 1",
                source,long.Parse(stamp.Groups["at"].Value),stamp.Groups["seq"].Success?long.Parse(stamp.Groups["seq"].Value):0);
            if(newer.ExecuteScalar()==null) return data;
        }

        // Keep current inventory and professions, replacing only the auction rows.
        var body = new System.Text.StringBuilder(Market.Replace(data,"").TrimEnd()[..^1]);
        using var offers = Command("""
            SELECT s.at,o.item,o.size,o.buy,o.n FROM offers o JOIN scans s ON s.id=o.scan
            WHERE s.id=(SELECT id FROM scans WHERE source=$0 AND at>=$1 ORDER BY at DESC,seq DESC LIMIT 1)
            """,source,Cutoff);
        using var rows = offers.ExecuteReader();
        long at=0;
        int count=0;
        while (rows.Read())
        {
            at=rows.GetInt64(0);
            int n=rows.GetInt32(4);
            body.Append($"\"A|{rows.GetInt32(1)}|{rows.GetInt32(2)}|{rows.GetInt64(3)}|{n}\",");
            count+=n;
        }
        return body.Append($"\"M|{at}|{count}|0|{house}\"}}").ToString();
    }
    public bool Import(string path)
    {
        // Match Python st_mtime_ns on Windows (100ns resolution).
        long Stamp() => (File.GetLastWriteTimeUtc(path).Ticks - DateTime.UnixEpoch.Ticks) * 100;
        long stamp = Stamp();
        using var lookup = Command("SELECT 1 FROM snapshots WHERE source=$0 AND stamp=$1", path, stamp);
        if (lookup.ExecuteScalar() != null) return false;
        if (stamp / 1000000000 < Cutoff) return false;
        var data = File.ReadAllText(path);
        if (Stamp() != stamp) throw new IOException("Export still changing.");
        ImportBatch(path,stamp,data);
        return true;
    }
    public string PriceHistory(string source, int item, bool unit)
    {
        var rows = Series(source,item,unit).TakeLast(20).Reverse().Select(x =>
            $"{DateTimeOffset.FromUnixTimeSeconds(x.At).LocalDateTime:MMM dd HH:mm} · {Ledger.Money(x.Ask)} · {x.Quantity} available");
        string history = "\n\nLowest observed asks per unit by scan\n" + string.Join("\n", rows);
        if (House(source)=="Unknown") return history;
        string other = House(source)=="Neutral" ? "Faction" : "Neutral";
        using var q=Command("""
            SELECT s.at,min(CASE WHEN $2 THEN o.buy ELSE o.buy/o.size END),sum(o.size*o.n)
            FROM scans s LEFT JOIN offers o ON o.scan=s.id AND o.item=$1
            WHERE s.id=(SELECT id FROM scans WHERE source=$0 AND at>=$3 ORDER BY at DESC,seq DESC LIMIT 1)
            GROUP BY s.id
            """,FileSource(source)+"|"+other,item,unit,Cutoff);
        using var r=q.ExecuteReader();
        if (!r.Read()) return history + $"\n{other} AH has no scan.";
        string ask = r.IsDBNull(1) ? "No buyout" : $"{Ledger.Money(r.GetInt64(1))} each, {r.GetInt64(2)} available";
        return history + $"\n{other} AH comparison ({DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)).LocalDateTime:g}) {ask}.";

    }

    public record Chat(long Id, string Title, bool Settled, bool Archived,string Source,long Last);
    public List<Chat> Chats(string source, bool all=false)
    {
        using var cmd = Command("""
            SELECT id,title,settled,archived,source,coalesce((SELECT max(at) FROM messages WHERE chat=chats.id),unixepoch())
            FROM chats WHERE source=$0 OR ($1 AND source!='demo')
            ORDER BY (SELECT max(id) FROM messages WHERE chat=chats.id) DESC,id DESC
            """, source,all);
        using var reader = cmd.ExecuteReader();
        List<Chat> result = [];
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3),reader.GetString(4),reader.GetInt64(5)));
        return result;
    }
    public long Create(string source, string title)
    {
        using var cmd = Command("INSERT INTO chats(source,title) VALUES($0,$1) RETURNING id", source, title);
        return (long)cmd.ExecuteScalar()!;
    }
    public void State(long id, bool settled, bool archived)
    {
        using var cmd = Command("UPDATE chats SET settled=$1, archived=$2 WHERE id=$0", id, settled, archived);
        cmd.ExecuteNonQuery();
    }
    public List<(string Speaker,string Body)> History(long id)
    {
        using var cmd = Command("SELECT speaker,body FROM messages WHERE chat=$0 ORDER BY id", id);
        using var reader = cmd.ExecuteReader();
        List<(string,string)> result = [];
        while (reader.Read()) result.Add((reader.GetString(0),reader.GetString(1)));
        return result;
    }
    // Only the transcript UI needs image data. Recall stays text-only.
    public IEnumerable<(string Speaker,string Body,byte[]? Preview)> Transcript(long id)
    {
        using var cmd = Command("SELECT speaker,body,preview FROM messages WHERE chat=$0 ORDER BY id", id);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            yield return (reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : (byte[])reader[2]);
    }
    public void Save(long id, string speaker, string msg, byte[]? preview = null)
    {
        using var cmd = Command("""
            BEGIN;
            INSERT INTO messages(chat,speaker,body,at,preview) SELECT id,$1,$2,unixepoch(),$3 FROM chats WHERE id=$0 AND archived=0;
            UPDATE chats SET settled=0 WHERE id=$0 AND $1='You' AND archived=0;
            COMMIT;
            """, id,speaker,msg,(object?)preview ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
    public Memory Recall(long id)
    {
        var lines = History(id);
        if (lines.Count <= 8) return new(lines,"");
        using var cached = Command("SELECT summary FROM highlights WHERE chat=$0 AND older_count=$1",id,lines.Count-8);
        if (cached.ExecuteScalar() is string text) return new(lines,text);
        string summary = string.Join("\n",lines.SkipLast(8).TakeLast(32).Select(x => {
            var parts = x.Body.Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string? total = parts.Skip(1).FirstOrDefault(line => Regex.IsMatch(line,@"profit|margin|total|net gain",RegexOptions.IgnoreCase));
            return x.Speaker + ": " + Memory.Clip(parts.FirstOrDefault() ?? "",140)
                + (total == null ? "" : " / " + Memory.Clip(total,120));
        }));
        using var save = Command("INSERT OR REPLACE INTO highlights VALUES($0,$1,$2)",id,lines.Count-8,summary);
        save.ExecuteNonQuery();
        return new(lines,summary);
    }
    public void Dispose() => db.Dispose();
}

// Immutable per-request transcript. Extract short summaries locally from older turns.
sealed class Memory(List<(string Speaker,string Body)> lines, string summary)
{
    internal static string Clip(string s,int limit) => s.Length <= limit ? s : s[..limit] + "...";
    public string Context()
    {
        var recent = lines.TakeLast(8).Select(x => x.Speaker + ": " + Clip(x.Body,2400));
        return "Older highlights:\n" + summary + "\nRecent messages:\n" + string.Join("\n",recent);
    }
    public string Search(string query, int offset)
    {
        var hits = lines.AsEnumerable().Reverse().Where(x => x.Body.Contains(query,StringComparison.OrdinalIgnoreCase))
            .Skip(Math.Max(0,offset)).Take(6).Select(x => {
                var start = Math.Max(0,x.Body.IndexOf(query,StringComparison.OrdinalIgnoreCase)-400);
                return x.Speaker + ": " + Clip(x.Body[start..],1600);
            });
        return string.Join("\n", hits);
    }
}
