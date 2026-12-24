using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    public class TechnicalAnalysisModel : PageModel
    {
        private readonly TechnicalAnalysisService _ta;
        private readonly FundamentalAnalysisService _fa;
        private readonly IolClient _iol;
        private readonly ApiQuota _quota;

        public TechnicalAnalysisModel(TechnicalAnalysisService ta, FundamentalAnalysisService fa, IolClient iol, ApiQuota quota)
        {
            _ta = ta; _fa = fa; _iol = iol; _quota = quota;
        }

        // Ficha individual
        public string? SelectedSymbol { get; set; }
        public TechnicalReport? Report { get; set; }
        public FundamentalReport? Fundamental { get; set; }
        public Decision? Decision { get; set; }
        public Holding? Holding { get; set; }

        // Tabla (portafolio o grupo del catálogo)
        public string? SelectedGroup { get; set; }
        public string ListTitle { get; set; } = "";
        public List<string> ListSymbols { get; set; } = new();
        public Dictionary<string, Holding> Holdings { get; set; } = new();

        public int TwelveDataUsed => _quota.UsedToday("twelvedata");
        public int TwelveDataLimit => ApiQuota.TwelveData.PerDay;

        public async Task OnGetAsync(string? symbol = null, string? group = null)
        {
            ViewData["Title"] = "Análisis técnico";
            if (string.Equals(symbol, "Ninguna", StringComparison.OrdinalIgnoreCase)) symbol = null;
            var token = await _iol.GetAccessTokenAsync(HttpContext);

            if (!string.IsNullOrWhiteSpace(symbol))
            {
                SelectedSymbol = AssetCatalog.Resolve(symbol).Symbol;
                Report = await _ta.AnalyzeAsync(SelectedSymbol, token, includeChart: true);
                var holdings = await PortfolioHoldings.LoadAsync(_iol, token);
                Holding = holdings.TryGetValue(SelectedSymbol, out var h) ? h.Holding : null;
                // Fundamentales solo desde la caché: la ficha técnica no gasta cupo de Alpha Vantage.
                Fundamental = await _fa.AnalyzeAsync(SelectedSymbol, Report.Currency == "USD" ? Report.Price : null, withStatements: false, cacheOnly: true);
                Decision = DecisionEngine.Combine(Fundamental.Error == null ? Fundamental : null, Report, Holding);
                ViewData["Title"] = $"{SelectedSymbol} · Análisis técnico";
                return;
            }

            if (!string.IsNullOrWhiteSpace(group))
            {
                SelectedGroup = group;
                ListTitle = group;
                ListSymbols = AssetCatalog.All.Where(a => a.Group == group).Select(a => a.Symbol).ToList();
            }
            var mine = await PortfolioHoldings.LoadAsync(_iol, token);
            Holdings = mine.ToDictionary(k => k.Key, v => v.Value.Holding);
            if (SelectedGroup == null)
            {
                ListTitle = "Mi portafolio";
                ListSymbols = mine.Values.OrderByDescending(i => i.Holding.Valorizado).Select(i => i.Asset.Symbol).ToList();
            }
        }

        /// <summary>Una fila de la tabla (la página las pide de a una para mostrar el progreso).</summary>
        public async Task<IActionResult> OnGetRowAsync(string symbol)
        {
            var token = await _iol.GetAccessTokenAsync(HttpContext);
            var r = await _ta.AnalyzeAsync(symbol, token, includeChart: false);
            return new JsonResult(r);
        }
    }
}
