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

        public async Task OnGetAsync(string? symbol = null, string? group = null, string? symbols = null, string? title = null)
        {
            ViewData["Title"] = "Análisis técnico";
            if (string.Equals(symbol, "Ninguna", StringComparison.OrdinalIgnoreCase)) symbol = null;
            var token = await _iol.GetAccessTokenAsync(HttpContext);

            if (!string.IsNullOrWhiteSpace(symbol))
            {
                SelectedSymbol = AssetCatalog.Resolve(symbol).Symbol;
                Report = await _ta.AnalyzeAsync(SelectedSymbol, token, includeChart: true);
                var holdings = await PortfolioHoldings.LoadAsync(_iol, token, HttpContext.RequestServices.GetService<MarketQuotesService>());
                Holding = holdings.TryGetValue(SelectedSymbol, out var h) ? h.Holding : null;
                // Fundamentales de la SEC (sin cupo); los analistas solo si ya estaban guardados.
                Fundamental = await _fa.AnalyzeAsync(SelectedSymbol, token, includeAnalysts: false);
                Decision = DecisionEngine.Combine(Fundamental.Error == null ? Fundamental : null, Report, Holding);
                ViewData["Title"] = $"{SelectedSymbol} · Análisis técnico";
                return;
            }

            if (!string.IsNullOrWhiteSpace(symbols))
            {
                // Selección que llega del ranking por sector (máximo 40 para no agotar el cupo de precios)
                ListSymbols = symbols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => AssetCatalog.Resolve(x).Symbol).Distinct().Take(40).ToList();
                SelectedGroup = "sel:" + string.Join(",", ListSymbols);
                ListTitle = string.IsNullOrWhiteSpace(title) ? "Selección" : title.Trim()[..Math.Min(60, title.Trim().Length)];
            }
            else if (!string.IsNullOrWhiteSpace(group))
            {
                SelectedGroup = group;
                ListTitle = group;
                ListSymbols = AssetCatalog.All.Where(a => a.Group == group).Select(a => a.Symbol).ToList();
            }
            var mine = await PortfolioHoldings.LoadAsync(_iol, token, HttpContext.RequestServices.GetService<MarketQuotesService>());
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
