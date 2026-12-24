using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Arma el reporte técnico de un activo: trae velas (con caché y respetando el cupo),
    /// trae el S&P 500 para la fuerza relativa y delega los cálculos en <see cref="TechnicalEngine"/>.
    /// </summary>
    public class TechnicalAnalysisService
    {
        private readonly MarketDataService _market;

        public TechnicalAnalysisService(MarketDataService market) => _market = market;

        public async Task<TechnicalReport> AnalyzeAsync(string symbol, string? iolAccessToken, bool includeChart = false)
        {
            var asset = AssetCatalog.Resolve(symbol);
            return await AnalyzeAsync(asset, iolAccessToken, includeChart);
        }

        public async Task<TechnicalReport> AnalyzeAsync(Asset asset, string? iolAccessToken, bool includeChart = false)
        {
            var data = await _market.GetDailyAsync(asset, iolAccessToken);
            TechnicalReport report;
            if (data.Candles == null || data.Candles.Count == 0)
            {
                report = new TechnicalReport { Error = data.Error ?? "Sin datos." };
            }
            else
            {
                // Fuerza relativa solo tiene sentido contra el S&P 500 para activos en dólares.
                List<Candle>? bench = null;
                if (asset.Source == PriceSource.TwelveData && !asset.IsCrypto && asset.Symbol != "SPY")
                    bench = (await _market.GetDailyAsync(AssetCatalog.Resolve("SPY"), iolAccessToken)).Candles;

                report = TechnicalEngine.Build(data.Candles, bench, includeChart);
                report.AsOfUtc = data.AsOfUtc;
                report.Stale = data.Stale;
            }

            report.Symbol = asset.Symbol;
            report.Name = asset.Name;
            report.Group = asset.Group;
            report.Currency = asset.Currency;
            report.DataSymbol = asset.TwelveDataSymbol ?? $"{asset.Symbol} (BYMA)";
            return report;
        }
    }
}
