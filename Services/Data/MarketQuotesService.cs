using System.Globalization;
using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Dólar (oficial, MEP, CCL, blue, cripto, tarjeta) y bitcoin, de fuentes públicas sin clave.
    /// Se guardan 5 minutos para no pegarle a las APIs en cada página.
    /// </summary>
    public class MarketQuotesService
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<MarketQuotesService> _log;

        public MarketQuotesService(HttpClient http, DataCache cache, ILogger<MarketQuotesService> log)
        {
            _http = http; _cache = cache; _log = log;
        }

        public class Dolar
        {
            public string Casa { get; set; } = "";
            public string Nombre { get; set; } = "";
            public decimal? Compra { get; set; }
            public decimal? Venta { get; set; }
            public DateTime? Fecha { get; set; }
        }

        public class Snapshot
        {
            public List<Dolar> Dolares { get; set; } = new();
            public decimal? Btc { get; set; }
            public decimal? BtcChange24h { get; set; }
            public DateTime? AsOfUtc { get; set; }
            public bool Stale { get; set; }
            /// <summary>Dólar MEP (venta): el que se usa para pasar el portafolio a dólares.</summary>
            public decimal? Mep => Dolares.FirstOrDefault(d => d.Casa == "bolsa")?.Venta;
        }

        public async Task<Snapshot> GetAsync()
        {
            var dolaresTask = _cache.GetOrCreateAsync("mkt_dolares", Ttl, FetchDolaresAsync);
            var btcTask = _cache.GetOrCreateAsync("mkt_btc", Ttl, FetchBtcAsync);
            await Task.WhenAll(dolaresTask, btcTask);
            var d = dolaresTask.Result; var b = btcTask.Result;
            return new Snapshot
            {
                Dolares = d.Value ?? new(),
                Btc = b.Value?.Length > 0 ? b.Value[0] : null,
                BtcChange24h = b.Value?.Length > 1 ? b.Value[1] : null,
                AsOfUtc = d.SavedUtc ?? b.SavedUtc,
                Stale = d.Stale || b.Stale,
            };
        }

        private async Task<List<Dolar>?> FetchDolaresAsync()
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync("https://dolarapi.com/v1/dolares"));
                var list = new List<Dolar>();
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    list.Add(new Dolar
                    {
                        Casa = Str(e, "casa") ?? "",
                        Nombre = Str(e, "nombre") ?? "",
                        Compra = Num(e, "compra"),
                        Venta = Num(e, "venta"),
                        Fecha = DateTime.TryParse(Str(e, "fechaActualizacion"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var f) ? f : null,
                    });
                }
                return list.Count > 0 ? list : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "No se pudo traer el dólar de dolarapi.com");
                return null;
            }
        }

        /// <summary>[precio en USD, variación 24 h %]. CoinGecko y, si falla, Coinbase (sin variación).</summary>
        private async Task<decimal[]?> FetchBtcAsync()
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(
                    "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=usd&include_24hr_change=true"));
                var btc = doc.RootElement.GetProperty("bitcoin");
                var price = Num(btc, "usd");
                if (price is > 0) return Num(btc, "usd_24h_change") is decimal ch ? new[] { price.Value, ch } : new[] { price.Value };
            }
            catch (Exception ex) { _log.LogInformation(ex, "CoinGecko no respondió; pruebo Coinbase"); }
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync("https://api.coinbase.com/v2/prices/BTC-USD/spot"));
                var amount = Str(doc.RootElement.GetProperty("data"), "amount");
                if (decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && p > 0) return new[] { p };
            }
            catch (Exception ex) { _log.LogWarning(ex, "No se pudo traer el precio del bitcoin"); }
            return null;
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static decimal? Num(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }
    }
}
