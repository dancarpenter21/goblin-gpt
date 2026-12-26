using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GoblinGPT;

// Fetch only fixed Blizzard feeds. Search terms, characters and chat stay local.
static class Forever
{
    const string Root = "https://us.forums.blizzard.com/en/wow/";
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    { BaseAddress = new Uri(Root), Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 4000000 };
    internal record Note(long At, string Text, string Url, bool Dated);
    static List<Note> notes = [];
    static long fetched;
    static async Task<JsonNode> Get(string path) => JsonNode.Parse(await Client.GetStringAsync(path))!;
    internal static async Task<string> Search(string term)
    {
        if (Store.Now - fetched > 900)
        {
            List<Note> fresh = [];
            IEnumerable<int> ids = [2403040];
            try
            {
                var section = await Get("c/wow-forever/wow-forever-bug-report/352.json");
                ids = section["topic_list"]!["topics"]!.AsArray()
                    .Where(t => t!["title"]!.ToString().Contains("Hotfixes", StringComparison.OrdinalIgnoreCase))
                    .Select(t => (int)t!["id"]!).Append(2403040).Distinct().Take(2);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
            foreach (int id in ids)
            {
                try
                {
                    var topic = await Get($"t/{id}.json");
                    if ((int?)topic["category_id"] == 352 && topic["title"]!.ToString().Contains("Forever"))
                        foreach (var post in topic["post_stream"]!["posts"]!.AsArray())
                        {
                            if ((bool?)post!["staff"] != true) continue;
                            string url = Root + $"t/{id}/" + post["post_number"];
                            string body = WebUtility.HtmlDecode(Regex.Replace(post["cooked"]!.ToString(), "<[^>]+>", " "));
                            var date = DateTimeOffset.Parse(post["created_at"]!.ToString());
                            bool dated = false;
                            foreach (string line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                if (DateTimeOffset.TryParseExact(line, "MMMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var day))
                                { date = day; dated = true; continue; }
                                fresh.Add(new(date.ToUnixTimeSeconds(), line, url, dated));
                            }
                        }
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
            }
            try
            {
                var data = await Get("search.json?q=category%3A347%20%40Kaivax%20order%3Alatest");
                var topics = data["topics"]!.AsArray().Where(t => (int?)t!["category_id"] == 347).ToDictionary(t => (int)t!["id"]!, t => t!["title"]!.ToString());
                foreach (var p in data["posts"]!.AsArray())
                {
                    int id = (int)p!["topic_id"]!;
                    if (p["username"]?.ToString() != "Kaivax" || (int?)p["post_number"] != 1 || !topics.TryGetValue(id, out var title)) continue;
                    fresh.Add(new(DateTimeOffset.Parse(p["created_at"]!.ToString()).ToUnixTimeSeconds(),
                        title + " — " + p["blurb"], Root + "t/" + id + "/1", false));
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
            notes = fresh.Where(x => x.At >= Store.Cutoff).DistinctBy(x => (x.At, x.Text)).ToList();
            fetched = Store.Now;
        }
        var hits = notes.Where(x => x.At >= Store.Cutoff && x.Text.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.At).Take(20).ToArray();
        return hits.Length == 0 ? "No verified match in available WoW Forever sources. Coverage is incomplete." :
            string.Join("\n", hits.Select(x => $"{DateTimeOffset.FromUnixTimeSeconds(x.At):yyyy-MM-dd} {(x.Dated ? "hotfix" : "publication only")} {x.Text} {x.Url}"));
    }
}
