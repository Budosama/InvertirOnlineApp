using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Análisis fundamental sin cupo diario:
    /// - Estados contables: SEC EDGAR (oficial, gratis, sin clave). Fuente principal.
    /// - Precio y rango de 52 semanas: velas de Twelve Data (ya guardadas por el análisis técnico).
    /// - Opcional: Alpha Vantage solo para consenso de analistas, P/E esperado, beta y descripción.
    ///   Se consulta únicamente en la ficha individual y si queda cupo; si no, se usa lo guardado o se omite.
    /// </summary>
    public class FundamentalAnalysisService
    {
        private static readonly TimeSpan OverviewTtl = TimeSpan.FromHours(24);

        private readonly HttpClient _http;
        private readonly IConfiguration _cfg;
        private readonly DataCache _cache;
        private readonly ApiQuota _quota;
        private readonly SecEdgarClient _sec;
        private readonly MarketDataService _market;
        private readonly ILogger<FundamentalAnalysisService> _log;

        public FundamentalAnalysisService(HttpClient http, IConfiguration cfg, DataCache cache, ApiQuota quota,
            SecEdgarClient sec, MarketDataService market, ILogger<FundamentalAnalysisService> log)
        {
            _http = http; _cfg = cfg; _cache = cache; _quota = quota; _sec = sec; _market = market; _log = log;
        }

        public bool AnalystsEnabled => !string.IsNullOrWhiteSpace(_cfg["AlphaVantage:ApiKey"]);
        public int AnalystQuotaUsed => _quota.UsedToday("alphavantage");
        public int AnalystQuotaLimit => ApiQuota.AlphaVantage.PerDay;
        public bool SecUserAgentConfigured => _sec.UserAgentConfigured;

        /// <param name="includeAnalysts">Consultar Alpha Vantage si no está guardado (gasta 1 de 25 consultas diarias).</param>
        public async Task<FundamentalReport> AnalyzeAsync(string symbol, string? iolAccessToken, bool includeAnalysts)
        {
            var asset = AssetCatalog.Resolve(symbol);
            if (!asset.HasFundamentals)
                return new FundamentalReport
                {
                    Symbol = asset.Symbol, Name = asset.Name, Group = asset.Group,
                    Error = asset.IsEtf ? "Es un ETF: no tiene balance propio. Mirá el análisis técnico."
                        : asset.IsCrypto ? "Las criptomonedas no tienen estados contables."
                        : "Esta acción solo cotiza en BYMA y no presenta balances ante la SEC.",
                };

            var secTask = _sec.GetFundamentalsAsync(asset.UsTicker!);
            var candlesTask = _market.GetDailyAsync(asset, iolAccessToken);
            await Task.WhenAll(secTask, candlesTask);
            var sec = secTask.Result;
            var candles = candlesTask.Result.Candles;

            if (sec.Data == null)
                return new FundamentalReport { Symbol = asset.Symbol, Name = asset.Name, Group = asset.Group, Error = sec.Error };

            FundamentalEngine.MarketSnapshot? market = null;
            if (candles is { Count: > 0 } && asset.Currency == "USD")
            {
                var year = candles.Skip(Math.Max(0, candles.Count - 252)).ToList();
                market = new FundamentalEngine.MarketSnapshot(candles[^1].Close, year.Max(c => c.High), year.Min(c => c.Low));
            }

            var av = await GetAnalystOverviewAsync(asset.UsTicker!, includeAnalysts);
            var report = FundamentalEngine.Build(asset, sec.Data, av, market);
            report.AsOfUtc = sec.AsOfUtc;
            report.Stale = sec.Stale;
            return report;
        }

        private async Task<AlphaVantageOverviewResponse?> GetAnalystOverviewAsync(string ticker, bool fetch)
        {
            var key = $"av_overview_{ticker}";
            var raw = fetch && AnalystsEnabled
                ? (await _cache.GetOrCreateAsync(key, OverviewTtl, () => FetchOverviewAsync(ticker))).Value
                : _cache.Peek<string>(key).Value;
            if (raw == null) return null;
            try
            {
                var ov = JsonSerializer.Deserialize<AlphaVantageOverviewResponse>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return string.IsNullOrWhiteSpace(ov?.Symbol) ? null : ov;
            }
            catch { return null; }
        }

        private async Task<string?> FetchOverviewAsync(string ticker)
        {
            if (!await _quota.AcquireAsync("alphavantage", ApiQuota.AlphaVantage)) return null;
            var url = $"https://www.alphavantage.co/query?function=OVERVIEW&symbol={Uri.EscapeDataString(ticker)}&apikey={Uri.EscapeDataString(_cfg["AlphaVantage:ApiKey"]!)}";
            try
            {
                var body = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("Information", out _) || root.TryGetProperty("Note", out _))
                {
                    _quota.MarkExhausted("alphavantage", ApiQuota.AlphaVantage);
                    return null;
                }
                return root.TryGetProperty("Symbol", out _) ? body : null;
            }
            catch (Exception ex)
            {
                _quota.Refund("alphavantage");
                _log.LogWarning(ex, "Alpha Vantage falló para {Ticker}", ticker);
                return null;
            }
        }
    }
}
