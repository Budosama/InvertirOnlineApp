using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Criptomonedas: tabla de las principales con su señal swing y detalle con gráfico, entrada, stop y objetivos.</summary>
    public class CriptoModel : PageModel
    {
        private readonly CryptoDataService _data;

        public CriptoModel(CryptoDataService data) { _data = data; }

        public List<SwingEngine.Report> Lista { get; } = new();
        public SwingEngine.Report? Detalle { get; private set; }
        public CryptoDataService.Coin? Moneda { get; private set; }
        public ChartData? Chart { get; private set; }
        public bool Stale { get; private set; }
        public string? Fuente { get; private set; }

        public record ChartData(List<long> T, List<decimal> O, List<decimal> H, List<decimal> L, List<decimal> C, List<decimal> V,
            List<decimal?> Ema20, List<decimal?> Ema50, List<decimal?> Ema200, List<decimal?> Rsi);

        public async Task<IActionResult> OnGetAsync(string? symbol)
        {
            ViewData["Title"] = "Cripto";
            var btcTask = _data.GetDailyAsync(CryptoDataService.Coins[0]);

            if (!string.IsNullOrWhiteSpace(symbol))
            {
                Moneda = CryptoDataService.Find(symbol);
                if (Moneda == null) return RedirectToPage("/Cripto");
                var (x, src, stale) = Moneda.Symbol == "BTC" ? await btcTask : await _data.GetDailyAsync(Moneda);
                var btc = (await btcTask).Candles;
                Stale = stale; Fuente = src;
                Detalle = SwingEngine.Analyze(Moneda.Symbol, Moneda.Name, x, btc);
                ViewData["Title"] = $"{Moneda.Name} ({Moneda.Symbol})";
                if (x.Count > 0)
                {
                    var c = x.Select(k => k.Close).ToList();
                    var e20 = Indicators.Ema(c, 20); var e50 = Indicators.Ema(c, 50); var e200 = Indicators.Ema(c, 200); var rsi = Indicators.Rsi(c, 14);
                    int from = Math.Max(0, x.Count - 365);
                    List<decimal?> Cut(decimal?[] s) => s.Skip(from).Select(v => v is decimal d ? Math.Round(d, 6) : (decimal?)null).ToList();
                    var w = x.Skip(from).ToList();
                    Chart = new ChartData(
                        w.Select(k => new DateTimeOffset(DateTime.SpecifyKind(k.Date, DateTimeKind.Utc)).ToUnixTimeSeconds()).ToList(),
                        w.Select(k => k.Open).ToList(), w.Select(k => k.High).ToList(), w.Select(k => k.Low).ToList(), w.Select(k => k.Close).ToList(), w.Select(k => k.Volume).ToList(),
                        Cut(e20), Cut(e50), Cut(e200), Cut(rsi));
                }
                return Page();
            }

            var btcData = await btcTask;
            var tasks = CryptoDataService.Coins.Select(async coin =>
            {
                var (x, _, stale) = coin.Symbol == "BTC" ? btcData : await _data.GetDailyAsync(coin);
                if (stale) Stale = true;
                return SwingEngine.Analyze(coin.Symbol, coin.Name, x, btcData.Candles);
            });
            Lista.AddRange((await Task.WhenAll(tasks)).OrderByDescending(r => r.Error == null).ThenByDescending(r => r.Score));
            return Page();
        }
    }
}
