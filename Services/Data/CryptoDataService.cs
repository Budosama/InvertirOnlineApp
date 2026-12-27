using System.Globalization;
using System.Text.Json;
using InvertirOnlineApp.Services.Analysis;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Velas diarias de criptomonedas en dólares desde Kraken (API pública, sin clave, ~720 días)
    /// y, si falla, Coinbase Exchange (300 días). Se guardan 1 hora.
    /// </summary>
    public class CryptoDataService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<CryptoDataService> _log;

        public CryptoDataService(HttpClient http, DataCache cache, ILogger<CryptoDataService> log)
        {
            _http = http; _cache = cache; _log = log;
            _http.DefaultRequestHeaders.UserAgent.Clear();
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CapitalLoop/1.0");
        }

        public record Coin(string Symbol, string Name, string Kraken, string Coinbase, string? Cedear);

        public static readonly IReadOnlyList<Coin> Coins = new List<Coin>
        {
            new("BTC", "Bitcoin", "XBTUSD", "BTC-USD", "IBIT"),
            new("ETH", "Ethereum", "ETHUSD", "ETH-USD", "ETHA"),
            new("SOL", "Solana", "SOLUSD", "SOL-USD", null),
            new("XRP", "XRP", "XRPUSD", "XRP-USD", null),
            new("ADA", "Cardano", "ADAUSD", "ADA-USD", null),
            new("DOGE", "Dogecoin", "XDGUSD", "DOGE-USD", null),
            new("AVAX", "Avalanche", "AVAXUSD", "AVAX-USD", null),
            new("LINK", "Chainlink", "LINKUSD", "LINK-USD", null),
            new("DOT", "Polkadot", "DOTUSD", "DOT-USD", null),
            new("LTC", "Litecoin", "LTCUSD", "LTC-USD", null),
        };

        public static Coin? Find(string symbol) => Coins.FirstOrDefault(c => c.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));

        public async Task<(List<Candle> Candles, string Source, bool Stale)> GetDailyAsync(Coin coin)
        {
            var r = await _cache.GetOrCreateAsync($"crypto_d1_{coin.Symbol}", TimeSpan.FromHours(1), async () =>
                await KrakenAsync(coin) ?? await CoinbaseAsync(coin));
            return (r.Value ?? new List<Candle>(), r.Value is { Count: > 300 } ? "Kraken" : "Coinbase", r.Stale);
        }

        /// <summary>Último precio (para alertas): ticker de Coinbase guardado 1 minuto; si falla, el último cierre diario.</summary>
        public async Task<decimal?> GetLastAsync(Coin coin)
        {
            var r = await _cache.GetOrCreateAsync($"crypto_last_{coin.Symbol}", TimeSpan.FromMinutes(1), async () =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(await _http.GetStringAsync($"https://api.exchange.coinbase.com/products/{coin.Coinbase}/ticker"));
                    return doc.RootElement.TryGetProperty("price", out var p) ? (decimal?)D(p) : null;
                }
                catch (Exception ex) { _log.LogInformation("Ticker de {Coin}: {Msg}", coin.Symbol, ex.Message); return null; }
            });
            if (r.Value is > 0) return r.Value;
            var d = _cache.Peek<List<Candle>>($"crypto_d1_{coin.Symbol}").Value;
            return d is { Count: > 0 } ? d[^1].Close : null;
        }

        private async Task<List<Candle>?> KrakenAsync(Coin coin)
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync($"https://api.kraken.com/0/public/OHLC?pair={coin.Kraken}&interval=1440"));
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Array && err.GetArrayLength() > 0) return null;
                var result = root.GetProperty("result");
                var series = result.EnumerateObject().FirstOrDefault(p => p.Name != "last" && p.Value.ValueKind == JsonValueKind.Array).Value;
                if (series.ValueKind != JsonValueKind.Array) return null;
                var list = new List<Candle>();
                foreach (var k in series.EnumerateArray())
                {
                    // [tiempo, apertura, máximo, mínimo, cierre, vwap, volumen, operaciones]
                    var t = DateTimeOffset.FromUnixTimeSeconds(k[0].GetInt64()).UtcDateTime;
                    list.Add(new Candle(t, D(k[1]), D(k[2]), D(k[3]), D(k[4]), D(k[6])));
                }
                return list.Count > 30 ? list.OrderBy(c => c.Date).ToList() : null;
            }
            catch (Exception ex)
            {
                _log.LogInformation("Kraken no respondió para {Coin}: {Msg}", coin.Symbol, ex.Message);
                return null;
            }
        }

        private async Task<List<Candle>?> CoinbaseAsync(Coin coin)
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync($"https://api.exchange.coinbase.com/products/{coin.Coinbase}/candles?granularity=86400"));
                var list = new List<Candle>();
                foreach (var k in doc.RootElement.EnumerateArray())
                {
                    // [tiempo, mínimo, máximo, apertura, cierre, volumen], de la más nueva a la más vieja
                    var t = DateTimeOffset.FromUnixTimeSeconds(k[0].GetInt64()).UtcDateTime;
                    list.Add(new Candle(t, D(k[3]), D(k[2]), D(k[1]), D(k[4]), D(k[5])));
                }
                return list.Count > 30 ? list.OrderBy(c => c.Date).ToList() : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning("No se pudieron traer velas de {Coin}: {Msg}", coin.Symbol, ex.Message);
                return null;
            }
        }

        private static decimal D(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Number => e.GetDecimal(),
            JsonValueKind.String => decimal.Parse(e.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture),
            _ => 0,
        };
    }
}
