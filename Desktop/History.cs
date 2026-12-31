using System.Text.RegularExpressions;
namespace GoblinGPT;

sealed partial class Store
{
    internal Store OpenReader() => new(new FileInfo(db.DataSource));
    Store(FileInfo file)
    {
        db = new(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = file.FullName,
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        db.Open();
    }
    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    internal static long Cutoff => Now - 60 * 86400;
    void Exec(string sql, params object[] args)
    {
        using var c = Command(sql, args);
        c.ExecuteNonQuery();
    }
    void InitializeHistory()
    {
        using var tx = db.BeginTransaction();
        using var version = Command("PRAGMA user_version");
        if ((long)version.ExecuteScalar()! == 0)
        {
            Exec("""
                DROP TABLE IF EXISTS highlights;
                DROP TABLE IF EXISTS messages;
                DROP TABLE IF EXISTS chats;
                DELETE FROM history;
                CREATE TABLE chats(id INTEGER PRIMARY KEY AUTOINCREMENT,source TEXT,title TEXT,settled INTEGER DEFAULT 0,archived INTEGER DEFAULT 0);
                CREATE TABLE messages(id INTEGER PRIMARY KEY,chat INTEGER REFERENCES chats(id),speaker TEXT,body TEXT,at INTEGER);
                CREATE INDEX transcript ON messages(chat,id);
                CREATE TABLE highlights(chat INTEGER PRIMARY KEY,older_count INTEGER,summary TEXT);
                CREATE TABLE scans(id INTEGER PRIMARY KEY,source TEXT,seq INTEGER,at INTEGER, UNIQUE(source,at,seq));
                CREATE INDEX chronology ON scans(source,at);
                CREATE TABLE offers(scan INTEGER,item INTEGER,size INTEGER,buy INTEGER,n INTEGER,
                    PRIMARY KEY(scan,item,size,buy)) WITHOUT ROWID;
                CREATE TABLE events(source TEXT,seq INTEGER,at INTEGER,kind TEXT,item INTEGER,qty INTEGER,copper INTEGER,detail TEXT,
                    PRIMARY KEY(source,at,seq)) WITHOUT ROWID;
                CREATE TABLE preferences(key TEXT PRIMARY KEY,value TEXT);
                PRAGMA user_version=1;
                """);
            using var q = Command("SELECT source,data FROM snapshots WHERE stamp >= $0 ORDER BY stamp", Cutoff * 1000000000);
            using var r = q.ExecuteReader();
            while (r.Read()) ReadScans(r.GetString(0), r.GetString(1));
            r.Close();
            Exec("DELETE FROM snapshots WHERE stamp < (SELECT max(s.stamp) FROM snapshots s WHERE s.source=snapshots.source)");
        }
        if ((long)version.ExecuteScalar()! == 1)
            Exec("ALTER TABLE messages ADD COLUMN preview BLOB; PRAGMA user_version=2;");
        Exec("""
            CREATE TABLE IF NOT EXISTS auction_tests(
                source TEXT, auction INTEGER, first_seen INTEGER, label TEXT NOT NULL,
                PRIMARY KEY(source,auction));
            """);
        tx.Commit();
    }
    public string Preference(string key)
    {
        using var q = Command("SELECT value FROM preferences WHERE key=$0", key);
        return q.ExecuteScalar() as string ?? "";
    }
    public void Preference(string key, string value) => Exec("INSERT OR REPLACE INTO preferences VALUES($0,$1)", key, value);

    bool firstCleanup = true;
    public bool Expire()
    {
        using var tx = db.BeginTransaction();
        using var stale = Command("SELECT EXISTS(SELECT 1 FROM messages WHERE at<$0) OR EXISTS(SELECT 1 FROM scans WHERE at<$0)", Cutoff);
        bool refresh = (long)stale.ExecuteScalar()! != 0;
        Exec("""
            DELETE FROM offers WHERE scan IN (SELECT id FROM scans WHERE at<$0);
            DELETE FROM scans WHERE at<$0;
            DELETE FROM events WHERE at<$0;
            DELETE FROM auction_tests WHERE first_seen<$0;
            DELETE FROM highlights WHERE chat IN (SELECT chat FROM messages WHERE at<$0);
            UPDATE chats SET title=coalesce((SELECT substr(body,1,80) FROM messages WHERE chat=chats.id AND at>=$0 AND speaker='You' ORDER BY id LIMIT 1),'Conversation')
            WHERE id IN (SELECT chat FROM messages WHERE at<$0);
            DELETE FROM messages WHERE at<$0;
            DELETE FROM chats WHERE NOT EXISTS(SELECT 1 FROM messages WHERE chat=chats.id);
            """, Cutoff);
        // Keep only the character identity for dormant characters.
        using var q = Command("SELECT source,stamp,data FROM snapshots WHERE stamp<$0 AND data NOT LIKE '%|0|0\"}%'", Cutoff * 1000000000);
        using var r = q.ExecuteReader();
        List<(string, long, string)> old = [];
        while (r.Read()) old.Add((r.GetString(0), r.GetInt64(1), r.GetString(2)));
        r.Close();
        foreach (var (source, stamp, data) in old)
        {
            string h = Regex.Match(data, @"H\|1\|[^|]+\|[^|]+\|").Value;
            if (h != "") Exec("UPDATE snapshots SET data=$2 WHERE source=$0 AND stamp=$1", source, stamp, "GoblinLedger = {\"" + h + "0|0\"}");
        }
        if (refresh || firstCleanup)
        {
            firstCleanup = false;
            using var check = Command("SELECT source,stamp,data FROM snapshots WHERE instr(data, 'M|')>0");
            using var reader = check.ExecuteReader();
            List<(string, long, string)> expired = [];
            while (reader.Read())
            {
                string text = reader.GetString(2);
                var match = Regex.Match(text, @"M\|(\d+)\|");
                if (match.Success && long.Parse(match.Groups[1].Value) < Cutoff)
                    expired.Add((reader.GetString(0), reader.GetInt64(1), Market.Replace(text, "")));
            }
            reader.Close();
            foreach (var (src, stamp, body) in expired)
                Exec("UPDATE snapshots SET data=$2 WHERE source=$0 AND stamp=$1", src, stamp, body);
        }
        tx.Commit();
        return refresh || old.Count > 0;
    }
    static readonly Regex Journal = new(@"""([JE])\|([^""]*)""", RegexOptions.Compiled);
    static readonly Regex Market = new(@"""[MA]\|[^""]*""", RegexOptions.Compiled);
    static readonly Regex Listing = new(@"""A\|(\d+)\|(\d+)\|(\d+)""", RegexOptions.Compiled);
    void ImportBatch(string source, long stamp, string data)
    {
        string current = Journal.Replace(data, "");
        _ = new Ledger(current);
        using var tx = db.BeginTransaction();
        ReadScans(source, data);
        var m = Regex.Match(current, @"M\|(\d+)\|");
        if (m.Success && long.Parse(m.Groups[1].Value) < Cutoff) current = Market.Replace(current, "");
        Exec("DELETE FROM snapshots WHERE source=$0; INSERT INTO snapshots VALUES($0,$1,$2)", source, stamp, current);
        tx.Commit();
    }
    void ReadScans(string source, string data)
    {
        foreach (Match row in Journal.Matches(data))
        {
            string[] a = row.Groups[2].Value.Split('|');
            long seq = long.Parse(a[0]), at = long.Parse(a[1]);
            if (at < Cutoff) continue;
            if (row.Groups[1].Value == "E")
            {
                if (a.Length != 7) throw new InvalidDataException("Incomplete event");
                Exec("INSERT OR IGNORE INTO events VALUES($0,$1,$2,$3,$4,$5,$6,$7)",
                    source, seq, at, a[2], int.Parse(a[3]), long.Parse(a[4]), long.Parse(a[5]), a[6]);
            }
            else
            {
                if (a.Length is not (4 or 5)) throw new InvalidDataException("Incomplete scan");
                SaveScan(MarketSource(source,a.ElementAtOrDefault(4)), seq, at, int.Parse(a[2]), Packed(a[3]));
            }
        }
        var stamp = Regex.Match(data, @"""M\|(\d+)\|(\d+)(?:\|(\d+))?(?:\|(\w+))?""");
        if (stamp.Success)
            SaveScan(MarketSource(source,stamp.Groups[4].Value), stamp.Groups[3].Success ? long.Parse(stamp.Groups[3].Value) : 0,
                long.Parse(stamp.Groups[1].Value), int.Parse(stamp.Groups[2].Value),
                Listing.Matches(data).Select(x => (int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value), long.Parse(x.Groups[3].Value), 1)));
    }
    // A pipe cannot occur in a Windows file path. Old scans retain their original key.
    internal static string FileSource(string source) => source.Split('|')[0];
    internal static string House(string source) => source.Split('|').ElementAtOrDefault(1) ?? "Unknown";
    static string MarketSource(string path,string? house) => house switch
    {
        null or "" or "Unknown" => path,
        "Neutral" or "Faction" => path + "|" + house,
        _ => throw new InvalidDataException("Invalid auction house")
    };

    static IEnumerable<(int, int, long, int)> Packed(string data)
    {
        foreach (var row in data.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var a = row.Split(',');
            yield return (int.Parse(a[0]), int.Parse(a[1]), long.Parse(a[2]), int.Parse(a[3]));
        }
    }
    void SaveScan(string source, long seq, long at, int expected, IEnumerable<(int Item, int Size, long Buy, int Count)> rows)
    {
        if (at < Cutoff) return;
        using var add = Command("INSERT OR IGNORE INTO scans(source,seq,at) VALUES($0,$1,$2) RETURNING id", source, seq, at);
        if (add.ExecuteScalar() is not long id) return;
        Dictionary<(int, int, long), int> groups = [];
        int count = 0;
        foreach (var (item, size, buy, n) in rows)
        {
            if (item <= 0 || size <= 0 || buy <= 0 || n <= 0) throw new InvalidDataException("Invalid historical offer");
            var key = (item, size, buy);
            groups[key] = groups.GetValueOrDefault(key) + n;
            count += n;
        }
        if (count != expected) throw new InvalidDataException("Incomplete historical scan");
        using var insert = Command("INSERT INTO offers VALUES($0,$1,$2,$3,$4)", id, 0, 0, 0, 0);
        foreach (var ((item, size, buy), n) in groups)
        {
            insert.Parameters[1].Value = item;
            insert.Parameters[2].Value = size;
            insert.Parameters[3].Value = buy;
            insert.Parameters[4].Value = n;
            insert.ExecuteNonQuery();
        }
    }
    internal record Point(long At, long Ask, long Quantity);
    public List<Point> Series(string source, int item, bool unit)
    {
        using var q = Command("""
            SELECT s.at,min(CASE WHEN $2 THEN buy ELSE buy/size END),sum(size*n)
            FROM scans s CROSS JOIN offers o ON o.scan=s.id
            WHERE s.source=$0 AND o.item=$1 AND s.at>=$3 GROUP BY s.id ORDER BY s.at,s.seq
            """, source, item, unit, Cutoff);
        using var r = q.ExecuteReader();
        List<Point> result = [];
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
        return result;
    }
}
