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
