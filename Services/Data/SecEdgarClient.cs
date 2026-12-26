using System.Net;
using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Estados contables oficiales desde SEC EDGAR (data.sec.gov). Gratis, sin clave y sin cupo diario;
    /// el único límite es 10 consultas por segundo, y la SEC pide identificarse con un User-Agent
    /// "Nombre email" (configuración Sec:UserAgent / variable de entorno Sec__UserAgent).
    /// Los datos se guardan 24 h: las empresas presentan balances cada 3 meses.
    /// </summary>
    public class SecEdgarClient
    {
        private static readonly TimeSpan FactsTtl = TimeSpan.FromHours(24);
        private static readonly TimeSpan TickersTtl = TimeSpan.FromDays(7);
        private static readonly SemaphoreSlim Gate = new(1, 1);
        private static DateTime _lastCall = DateTime.MinValue;

        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<SecEdgarClient> _log;

        public SecEdgarClient(HttpClient http, DataCache cache, IConfiguration cfg, ILogger<SecEdgarClient> log)
        {
            _http = http; _cache = cache; _log = log;
            var ua = cfg["Sec:UserAgent"];
            if (string.IsNullOrWhiteSpace(ua)) ua = "CapitalLoop/1.0 (configurar Sec__UserAgent con nombre y email)";
            _http.DefaultRequestHeaders.UserAgent.Clear();
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ua);
            UserAgentConfigured = !string.IsNullOrWhiteSpace(cfg["Sec:UserAgent"]);
        }

        public bool UserAgentConfigured { get; }

        public record Result(SecFundamentals? Data, DateTime? AsOfUtc, bool Stale, string? Error);

        public async Task<Result> GetFundamentalsAsync(string ticker)
        {
            ticker = ticker.ToUpperInvariant();
            string? error = null;
            var res = await _cache.GetOrCreateAsync($"sec_facts_{ticker}", FactsTtl, async () =>
            {
                var (cik, mapOk) = await GetCikAsync(ticker);
                if (!mapOk) { error = "No se pudo conectar con la SEC para buscar la empresa."; return null; }
                if (cik == null) { error = $"{ticker} no presenta balances ante la SEC."; return null; }
                var url = $"https://data.sec.gov/api/xbrl/companyfacts/CIK{cik:D10}.json";
                using var resp = await SendAsync(url);
                if (resp == null) { error = "No se pudo conectar con la SEC."; return null; }
                if (resp.StatusCode == HttpStatusCode.NotFound) { error = $"La SEC no tiene datos XBRL para {ticker}."; return null; }
                if (!resp.IsSuccessStatusCode)
                {
                    error = resp.StatusCode == HttpStatusCode.Forbidden
                        ? "La SEC rechazó la consulta: configurá Sec__UserAgent con tu nombre y email."
                        : $"La SEC respondió {(int)resp.StatusCode}.";
                    return null;
                }
                SecFundamentals data;
                try
                {
                    await using var stream = await resp.Content.ReadAsStreamAsync();
                    using var doc = await JsonDocument.ParseAsync(stream);
                    data = XbrlExtractor.Extract(doc.RootElement, ticker);
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "No se pudieron procesar los datos de la SEC para {Ticker}", ticker);
                    error = $"No se pudieron procesar los datos de la SEC para {ticker} ({ex.GetType().Name}). Se reintenta en la próxima consulta.";
                    return null;
                }
                if (data.Annual.Count == 0 && data.Ttm == null) { error = $"La SEC no tiene estados contables utilizables para {ticker}."; return null; }
                return data;
            });
            return new Result(res.Value, res.SavedUtc, res.Stale, res.Value == null ? error ?? "Sin datos de la SEC." : null);
        }

        public record Filing(DateTime Fecha, string Form, string[] Items, string Descripcion, string Url);

        /// <summary>
        /// Presentaciones recientes ante la SEC (8-K, 10-Q, 10-K, 6-K, 20-F) de los últimos días, guardadas 6 h.
        /// Son los avisos oficiales: resultados, cambios de directivos, acuerdos importantes, etc.
        /// </summary>
        public async Task<List<Filing>> GetRecentFilingsAsync(string ticker, int dias = 45)
        {
            ticker = ticker.ToUpperInvariant();
            var res = await _cache.GetOrCreateAsync($"sec_filings_{ticker}", TimeSpan.FromHours(6), async () =>
            {
                var (cik, mapOk) = await GetCikAsync(ticker);
                if (!mapOk || cik == null) return null;
                using var resp = await SendAsync($"https://data.sec.gov/submissions/CIK{cik:D10}.json");
                if (resp == null || !resp.IsSuccessStatusCode) return null;
                try
                {
                    await using var stream = await resp.Content.ReadAsStreamAsync();
                    using var doc = await JsonDocument.ParseAsync(stream);
                    var recent = doc.RootElement.GetProperty("filings").GetProperty("recent");
                    string[] Arr(string n) => recent.TryGetProperty(n, out var a) && a.ValueKind == JsonValueKind.Array
                        ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "").ToArray() : Array.Empty<string>();
                    var acc = Arr("accessionNumber"); var date = Arr("filingDate"); var form = Arr("form");
                    var items = Arr("items"); var doc1 = Arr("primaryDocument"); var desc = Arr("primaryDocDescription");
                    var list = new List<Filing>();
                    var desde = DateTime.UtcNow.Date.AddDays(-120);
                    for (int i = 0; i < acc.Length && i < 200; i++)
                    {
                        if (i >= date.Length || !DateTime.TryParse(date[i], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f)) continue;
                        if (f < desde) break; // vienen de la más nueva a la más vieja
                        var fm = i < form.Length ? form[i] : "";
                        if (!(fm is "8-K" or "10-Q" or "10-K" or "6-K" or "20-F" or "40-F" or "8-K/A" or "10-K/A")) continue;
                        var url = i < doc1.Length && doc1[i] != ""
                            ? $"https://www.sec.gov/Archives/edgar/data/{cik}/{acc[i].Replace("-", "")}/{doc1[i]}"
                            : $"https://www.sec.gov/cgi-bin/browse-edgar?action=getcompany&CIK={cik}&type={fm}";
                        list.Add(new Filing(f, fm, i < items.Length && items[i] != "" ? items[i].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>(),
                            i < desc.Length ? desc[i] : "", url));
                    }
                    return list;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "No se pudieron leer las presentaciones de la SEC de {Ticker}", ticker);
                    return null;
                }
            });
            var limite = DateTime.UtcNow.Date.AddDays(-dias);
            return (res.Value ?? new()).Where(f => f.Fecha >= limite).ToList();
        }

        private async Task<(int? cik, bool mapOk)> GetCikAsync(string ticker)
        {
            var map = await _cache.GetOrCreateAsync("sec_tickers", TickersTtl, async () =>
            {
                using var resp = await SendAsync("https://www.sec.gov/files/company_tickers.json");
                if (resp == null || !resp.IsSuccessStatusCode) return null;
                await using var stream = await resp.Content.ReadAsStreamAsync();
                using var doc = await JsonDocument.ParseAsync(stream);
                var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    var t = p.Value.GetProperty("ticker").GetString();
                    if (t != null && p.Value.GetProperty("cik_str").TryGetInt32(out var c)) dict.TryAdd(t, c);
                }
                return dict;
            });
            if (map.Value == null) return (null, false);
            if (map.Value.TryGetValue(ticker, out var cik) || map.Value.TryGetValue(ticker.Replace('.', '-'), out cik)) return (cik, true);
            return (null, true);
        }

        /// <summary>Una consulta a la vez y como máximo ~8 por segundo, por debajo del límite de la SEC.</summary>
        private async Task<HttpResponseMessage?> SendAsync(string url)
        {
            await Gate.WaitAsync();
            try
            {
                var wait = TimeSpan.FromMilliseconds(125) - (DateTime.UtcNow - _lastCall);
                if (wait > TimeSpan.Zero) await Task.Delay(wait);
                _lastCall = DateTime.UtcNow;
                return await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "SEC EDGAR falló: {Url}", url);
                return null;
            }
            finally { Gate.Release(); }
        }
    }
}
