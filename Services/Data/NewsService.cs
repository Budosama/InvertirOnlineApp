using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Titulares recientes desde Google News (RSS público, sin clave), con Yahoo Finance de respaldo
    /// para empresas de EE.UU. Se guardan 30 minutos por búsqueda.
    /// </summary>
    public class NewsService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<NewsService> _log;

        public NewsService(HttpClient http, DataCache cache, ILogger<NewsService> log)
        {
            _http = http; _cache = cache; _log = log;
            _http.DefaultRequestHeaders.UserAgent.Clear();
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; CapitalLoop/1.0; +https://github.com/)");
        }

        public class Item
        {
            public string Title { get; set; } = "";
            public string Source { get; set; } = "";
            public string Url { get; set; } = "";
            public DateTime PublishedUtc { get; set; }
        }

        /// <param name="english">true: noticias en inglés de EE.UU.; false: en castellano de Argentina.</param>
        /// <param name="yahooTicker">Ticker de EE.UU. para el respaldo de Yahoo Finance (opcional).</param>
        public async Task<List<Item>> SearchAsync(string query, bool english, string? yahooTicker = null, int dias = 14)
        {
            var key = "news_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{query}|{english}|{yahooTicker}"))).Substring(0, 16);
            var r = await _cache.GetOrCreateAsync(key, TimeSpan.FromMinutes(30), async () =>
            {
                var (hl, gl, ceid) = english ? ("en-US", "US", "US:en") : ("es-419", "AR", "AR:es-419");
                var url = $"https://news.google.com/rss/search?q={Uri.EscapeDataString(query + $" when:{dias}d")}&hl={hl}&gl={gl}&ceid={ceid}";
                var items = await FetchRssAsync(url);
                if ((items == null || items.Count == 0) && !string.IsNullOrEmpty(yahooTicker))
                    items = await FetchRssAsync($"https://feeds.finance.yahoo.com/rss/2.0/headline?s={Uri.EscapeDataString(yahooTicker)}&region=US&lang=en-US");
                return items is { Count: > 0 } ? items : null;
            });
            var desde = DateTime.UtcNow.AddDays(-dias);
            return (r.Value ?? new()).Where(i => i.PublishedUtc >= desde).OrderByDescending(i => i.PublishedUtc).ToList();
        }

        private async Task<List<Item>?> FetchRssAsync(string url)
        {
            try
            {
                using var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) { _log.LogInformation("Noticias: {Url} respondió {Status}", url, resp.StatusCode); return null; }
                var xml = XDocument.Parse(await resp.Content.ReadAsStringAsync());
                var list = new List<Item>();
                var seen = new HashSet<string>();
                foreach (var it in xml.Descendants("item"))
                {
                    var title = (string?)it.Element("title") ?? "";
                    var source = (string?)it.Element("source") ?? "";
                    // Google agrega " - Fuente" al final del título
                    if (source != "" && title.EndsWith(" - " + source)) title = title[..^(source.Length + 3)];
                    title = System.Net.WebUtility.HtmlDecode(title).Trim();
                    if (title == "") continue;
                    var norm = new string(title.ToLowerInvariant().Where(char.IsLetterOrDigit).Take(60).ToArray());
                    if (!seen.Add(norm)) continue; // misma noticia en varios medios
                    var link = (string?)it.Element("link") ?? "";
                    if (!link.StartsWith("http")) continue;
                    DateTime.TryParse((string?)it.Element("pubDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var pub);
                    list.Add(new Item { Title = title, Source = source, Url = link, PublishedUtc = pub == default ? DateTime.UtcNow : pub });
                    if (list.Count >= 25) break;
                }
                return list;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "No se pudieron leer noticias de {Url}", url);
                return null;
            }
        }
    }
}
