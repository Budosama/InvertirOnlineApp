using System.Globalization;
using System.Text.Json;
using InvertirOnlineApp.Services.Analysis;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Velas diarias con caché de 6 horas. Twelve Data para activos de EE.UU./cripto
    /// y la serie histórica de IOL para acciones que solo cotizan en BYMA.
    /// </summary>
    public class MarketDataService
    {
        private readonly HttpClient _http;
        private readonly IConfiguration _cfg;
        private readonly DataCache _cache;
        private readonly ApiQuota _quota;
        private readonly IolClient _iol;
        private readonly ILogger<MarketDataService> _log;

        public static readonly TimeSpan Ttl = TimeSpan.FromHours(6);

        public MarketDataService(HttpClient http, IConfiguration cfg, DataCache cache, ApiQuota quota, IolClient iol, ILogger<MarketDataService> log)
        {
            _http = http; _cfg = cfg; _cache = cache; _quota = quota; _iol = iol; _log = log;
        }

        public record CandlesResult(List<Candle>? Candles, DateTime? AsOfUtc, bool Stale, string? Error);

        public async Task<CandlesResult> GetDailyAsync(Asset asset, string? iolAccessToken)
        {
            if (asset.Source == PriceSource.Iol)
            {
                if (string.IsNullOrEmpty(iolAccessToken))
                    return new CandlesResult(null, null, true, "Esta acción solo cotiza en BYMA: hace falta la sesión de IOL para traer su historia.");
                var r = await _cache.GetOrCreateAsync($"candles_iol_{asset.Symbol}", Ttl,
                    () => _iol.GetDailyCandlesAsync(asset.Symbol, iolAccessToken));
                return new CandlesResult(r.Value, r.SavedUtc, r.Stale, r.Value == null ? "IOL no devolvió la serie histórica." : null);
            }

            string? error = null;
            var res = await _cache.GetOrCreateAsync($"candles_td_{asset.TwelveDataSymbol}", Ttl, async () =>
            {
                var (candles, err) = await FetchTwelveDataAsync(asset.TwelveDataSymbol!);
                error = err;
                return candles;
            });
            return new CandlesResult(res.Value, res.SavedUtc, res.Stale, res.Value == null ? error ?? "Sin datos." : null);
        }

        private async Task<(List<Candle>?, string?)> FetchTwelveDataAsync(string symbol)
        {
            var key = _cfg["TwelveData:ApiKey"];
            if (string.IsNullOrWhiteSpace(key)) return (null, "Falta configurar TwelveData:ApiKey.");
            if (!await _quota.AcquireAsync("twelvedata", ApiQuota.TwelveData))
                return (null, "Se agotó el cupo diario de Twelve Data (800). Se muestran datos guardados si hay.");

            var url = "https://api.twelvedata.com/time_series?interval=1day&outputsize=500&order=ASC" +
                      $"&symbol={Uri.EscapeDataString(symbol)}&apikey={Uri.EscapeDataString(key)}";
            string body;
            try { body = await _http.GetStringAsync(url); }
            catch (Exception ex)
            {
                _quota.Refund("twelvedata");
                _log.LogWarning(ex, "Twelve Data falló para {Symbol}", symbol);
                return (null, "No se pudo conectar con Twelve Data.");
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var st) && st.GetString() == "error")
            {
                var msg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                if (msg.Contains("for the day", StringComparison.OrdinalIgnoreCase))
                    _quota.MarkExhausted("twelvedata", ApiQuota.TwelveData);
                _log.LogWarning("Twelve Data {Symbol}: {Msg}", symbol, msg);
                return (null, $"Twelve Data: {msg}");
            }
            if (!root.TryGetProperty("values", out var values)) return (null, "Respuesta de Twelve Data sin valores.");

            var list = new List<Candle>();
            foreach (var v in values.EnumerateArray())
            {
                if (!DateTime.TryParse(v.GetProperty("datetime").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                var c = D(v, "close");
                if (c <= 0) continue;
                list.Add(new Candle(d, D(v, "open"), D(v, "high"), D(v, "low"), c, D(v, "volume")));
            }
            list.Sort((a, b) => a.Date.CompareTo(b.Date));
            return (list, null);
        }

        private static decimal D(JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) &&
            decimal.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
    }
}
