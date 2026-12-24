using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
namespace GoblinGPT;

sealed class Store : IDisposable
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
        using var migrate = Command("""
            BEGIN IMMEDIATE;
            CREATE TABLE IF NOT EXISTS chats(id INTEGER PRIMARY KEY, source TEXT, title TEXT,
                settled INTEGER DEFAULT 0, archived INTEGER DEFAULT 0, legacy INTEGER, UNIQUE(source,legacy));
            CREATE TABLE IF NOT EXISTS messages(id INTEGER PRIMARY KEY, chat INTEGER REFERENCES chats(id),
                speaker TEXT, body TEXT, original INTEGER UNIQUE);
            CREATE TABLE IF NOT EXISTS highlights(chat INTEGER PRIMARY KEY, older_count INTEGER, summary TEXT);
            CREATE INDEX IF NOT EXISTS transcript ON messages(chat,id);
            INSERT OR IGNORE INTO chats(source,title,legacy) SELECT DISTINCT source,'Earlier conversations',1 FROM history;
            INSERT OR IGNORE INTO messages(chat,speaker,body,original)
                SELECT c.id,h.speaker,h.message,h.rowid FROM history h JOIN chats c
                ON c.source=h.source AND c.legacy=1 ORDER BY h.rowid;
            COMMIT;
            """);
        migrate.ExecuteNonQuery();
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
        using var cmd = Command("SELECT source FROM snapshots GROUP BY source ORDER BY max(stamp) DESC");
        using var reader = cmd.ExecuteReader();
        List<string> list = [];
        while (reader.Read()) list.Add(reader.GetString(0));
        list.Add("demo");
        return list;
    }
    public string Snapshot(string source)
    {
        if (source == "demo") return Ledger.Demo;
        using var cmd = Command("SELECT data FROM snapshots WHERE source=$0 ORDER BY stamp DESC LIMIT 1", source);
        return (string)cmd.ExecuteScalar()!;
    }
    public bool Import(string path)
    {
        // Match Python st_mtime_ns on Windows (100ns resolution).
        long Stamp() => (File.GetLastWriteTimeUtc(path).Ticks - DateTime.UnixEpoch.Ticks) * 100;
        long stamp = Stamp();
        using var lookup = Command("SELECT 1 FROM snapshots WHERE source=$0 AND stamp=$1", path, stamp);
        if (lookup.ExecuteScalar() != null) return false;
        var data = File.ReadAllText(path);
        _ = new Ledger(data);
        if (Stamp() != stamp) throw new IOException("Export still changing.");
        using var save = Command("""
            INSERT OR IGNORE INTO snapshots VALUES ($0,$1,$2);
            DELETE FROM snapshots WHERE source=$0 AND stamp NOT IN
              (SELECT stamp FROM snapshots WHERE source=$0 ORDER BY stamp DESC LIMIT 10);
            """, path, stamp, data);
        save.ExecuteNonQuery();
        return true;
    }
    public string PriceHistory(string source, int item, bool unit)
    {
        using var cmd = Command("SELECT data FROM snapshots WHERE source=$0 ORDER BY stamp DESC LIMIT 10", source);
        using var reader = cmd.ExecuteReader();
        var offers = new Regex($"\"A\\|{item}\\|(\\d+)\\|(\\d+)\"");
        HashSet<long> seen = [];
        List<string> rows = [];
        while (reader.Read())
        {
            string data = reader.GetString(0);
            var stamp = Regex.Match(data, "\"M\\|(\\d+)\\|");
            if (!stamp.Success || !long.TryParse(stamp.Groups[1].Value, out long time) || !seen.Add(time)) continue;
            long? lowest = null;
            foreach (Match offer in offers.Matches(data))
            {
                long cost = long.Parse(offer.Groups[2].Value);
                if (!unit) cost /= long.Parse(offer.Groups[1].Value);
                lowest = Math.Min(lowest ?? cost, cost);
            }
            rows.Add($"{DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime:MMM dd HH:mm} · " +
                (lowest.HasValue ? Ledger.Money(lowest.Value) : "No buyout"));
        }
        return rows.Count == 0 ? "" : "\n\nLowest asks per unit by scan\n" + string.Join("\n", rows);
    }

    public record Chat(long Id, string Title, bool Settled, bool Archived);
    public List<Chat> Chats(string source)
    {
        using var cmd = Command("""
            SELECT id,title,settled,archived FROM chats WHERE source=$0
            ORDER BY (SELECT max(id) FROM messages WHERE chat=chats.id) DESC,id DESC
            """, source);
        using var reader = cmd.ExecuteReader();
        List<Chat> result = [];
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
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
    public void Save(long id, string speaker, string msg)
    {
        using var cmd = Command("""
            BEGIN;
            INSERT INTO messages(chat,speaker,body) SELECT id,$1,$2 FROM chats WHERE id=$0 AND archived=0;
            UPDATE chats SET settled=0 WHERE id=$0 AND $1='You' AND archived=0;
            COMMIT;
            """, id,speaker,msg);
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
