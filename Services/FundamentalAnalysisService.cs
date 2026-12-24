using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Datos fundamentales de Alpha Vantage (plan gratis: 25 consultas por día).
    /// - OVERVIEW: 1 consulta, se guarda 24 h. Es lo que usa la tabla.
    /// - Resultados, balance y flujo de fondos: 3 consultas, se guardan 30 días. Solo en la ficha.
    /// Si no queda cupo, se usa lo último guardado y se avisa.
    /// </summary>
    public class FundamentalAnalysisService
    {
        private static readonly TimeSpan OverviewTtl = TimeSpan.FromHours(24);
        private static readonly TimeSpan StatementsTtl = TimeSpan.FromDays(30);

        private readonly HttpClient _http;
        private readonly IConfiguration _cfg;
        private readonly DataCache _cache;
        private readonly ApiQuota _quota;
        private readonly ILogger<FundamentalAnalysisService> _log;
        private string? _lastError;

        public FundamentalAnalysisService(HttpClient http, IConfiguration cfg, DataCache cache, ApiQuota quota, ILogger<FundamentalAnalysisService> log)
        {
            _http = http; _cfg = cfg; _cache = cache; _quota = quota; _log = log;
        }

        public int QuotaUsedToday => _quota.UsedToday("alphavantage");
        public int QuotaPerDay => ApiQuota.AlphaVantage.PerDay;

        /// <param name="withStatements">Trae también los estados contables (3 consultas extra si no están guardados).</param>
        /// <param name="cacheOnly">No consulta la API: solo usa lo guardado (para no gastar cupo).</param>
        public async Task<FundamentalReport> AnalyzeAsync(string symbol, decimal? marketPrice, bool withStatements, bool cacheOnly = false)
        {
            var asset = AssetCatalog.Resolve(symbol);
            if (!asset.HasFundamentals)
                return new FundamentalReport
                {
                    Symbol = asset.Symbol, Name = asset.Name, Group = asset.Group,
                    Error = asset.IsEtf ? "Es un ETF: no tiene balance propio. Mirá el análisis técnico."
                        : asset.IsCrypto ? "Las criptomonedas no tienen estados contables."
                        : "Esta acción solo cotiza en BYMA y Alpha Vantage no tiene sus balances.",
                };

            var av = asset.AlphaVantageSymbol!;
            var ov = cacheOnly
                ? _cache.Peek<string>($"av_overview_{av}")
                : await _cache.GetOrCreateAsync($"av_overview_{av}", OverviewTtl, () => FetchAsync("OVERVIEW", av));

            AlphaVantageOverviewResponse? overview = null;
            if (ov.Value != null)
                overview = JsonSerializer.Deserialize<AlphaVantageOverviewResponse>(ov.Value, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (overview == null || string.IsNullOrWhiteSpace(overview.Symbol))
                return new FundamentalReport
                {
                    Symbol = asset.Symbol, Name = asset.Name, Group = asset.Group,
                    Error = cacheOnly ? "Todavía no hay datos fundamentales guardados."
                        : _lastError ?? $"Alpha Vantage no tiene datos para {av}.",
                };

            string? inc = null, bal = null, cf = null;
            string? notice = null;
            if (withStatements)
            {
                if (cacheOnly)
                {
                    inc = _cache.Peek<string>($"av_income_{av}").Value;
                    bal = _cache.Peek<string>($"av_balance_{av}").Value;
                    cf = _cache.Peek<string>($"av_cash_{av}").Value;
                }
                else
                {
                    inc = (await _cache.GetOrCreateAsync($"av_income_{av}", StatementsTtl, () => FetchAsync("INCOME_STATEMENT", av))).Value;
                    bal = (await _cache.GetOrCreateAsync($"av_balance_{av}", StatementsTtl, () => FetchAsync("BALANCE_SHEET", av))).Value;
                    cf = (await _cache.GetOrCreateAsync($"av_cash_{av}", StatementsTtl, () => FetchAsync("CASH_FLOW", av))).Value;
                }
                if (inc == null || bal == null || cf == null)
                    notice = "No se pudieron traer todos los estados contables (cupo de Alpha Vantage). El análisis usa solo el resumen.";
            }
            else
            {
                // En la tabla usamos los estados contables si ya están guardados, sin gastar cupo.
                inc = _cache.Peek<string>($"av_income_{av}").Value;
                bal = _cache.Peek<string>($"av_balance_{av}").Value;
                cf = _cache.Peek<string>($"av_cash_{av}").Value;
            }

            var report = FundamentalEngine.Build(asset, overview, inc, bal, cf, marketPrice);
            report.AsOfUtc = ov.SavedUtc;
            report.Stale = ov.Stale;
            report.Notice = notice;
            return report;
        }

        private async Task<string?> FetchAsync(string function, string symbol)
        {
            var key = _cfg["AlphaVantage:ApiKey"];
            if (string.IsNullOrWhiteSpace(key)) { _lastError = "Falta configurar AlphaVantage:ApiKey."; return null; }
            if (!await _quota.AcquireAsync("alphavantage", ApiQuota.AlphaVantage))
            {
                _lastError = $"Se agotó el cupo diario de Alpha Vantage ({QuotaPerDay} consultas). Mañana se renueva; mientras tanto se usa lo guardado.";
                return null;
            }

            var url = $"https://www.alphavantage.co/query?function={function}&symbol={Uri.EscapeDataString(symbol)}&apikey={Uri.EscapeDataString(key)}";
            try
            {
                var body = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                // Alpha Vantage avisa el límite con "Information" o "Note" en vez de un error HTTP.
                if (root.TryGetProperty("Information", out _) || root.TryGetProperty("Note", out _))
                {
                    _quota.MarkExhausted("alphavantage", ApiQuota.AlphaVantage);
                    _lastError = "Alpha Vantage avisó que no queda cupo por hoy (o que la clave es inválida).";
                    _log.LogWarning("Alpha Vantage sin cupo ({Function} {Symbol})", function, symbol);
                    return null;
                }
                if (root.ValueKind != JsonValueKind.Object || !root.EnumerateObject().Any()) return null;
                return body;
            }
            catch (Exception ex)
            {
                _quota.Refund("alphavantage");
                _lastError = "No se pudo conectar con Alpha Vantage.";
                _log.LogWarning(ex, "Alpha Vantage falló ({Function} {Symbol})", function, symbol);
                return null;
            }
        }
    }
}
