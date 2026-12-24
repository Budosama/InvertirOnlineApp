using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    public class FundamentalAnalysisModel : PageModel
    {
        private readonly FundamentalAnalysisService _fa;
        private readonly TechnicalAnalysisService _ta;
        private readonly IolClient _iol;

        public FundamentalAnalysisModel(FundamentalAnalysisService fa, TechnicalAnalysisService ta, IolClient iol)
        {
            _fa = fa; _ta = ta; _iol = iol;
        }

        public string? SelectedSymbol { get; set; }
        public FundamentalReport? Report { get; set; }
        public TechnicalReport? Technical { get; set; }
        public Decision? Decision { get; set; }
        public Holding? Holding { get; set; }

        public string? SelectedGroup { get; set; }
        public string ListTitle { get; set; } = "";
        public List<string> ListSymbols { get; set; } = new();
        public Dictionary<string, Holding> Holdings { get; set; } = new();

        public int QuotaUsed => _fa.QuotaUsedToday;
        public int QuotaLimit => _fa.QuotaPerDay;

        public async Task OnGetAsync(string? symbol = null, string? group = null)
        {
            ViewData["Title"] = "Análisis fundamental";
            if (string.Equals(symbol, "Ninguna", StringComparison.OrdinalIgnoreCase)) symbol = null;
            var token = await _iol.GetAccessTokenAsync(HttpContext);

            if (!string.IsNullOrWhiteSpace(symbol))
            {
                SelectedSymbol = AssetCatalog.Resolve(symbol).Symbol;
                // El técnico aporta el precio actual y el "cuándo" del veredicto.
                Technical = await _ta.AnalyzeAsync(SelectedSymbol, token, includeChart: false);
                var price = Technical.Error == null && Technical.Currency == "USD" ? Technical.Price : null;
                Report = await _fa.AnalyzeAsync(SelectedSymbol, price, withStatements: true);
                var holdings = await PortfolioHoldings.LoadAsync(_iol, token);
                Holding = holdings.TryGetValue(SelectedSymbol, out var h) ? h.Holding : null;
                Decision = DecisionEngine.Combine(Report.Error == null ? Report : null, Technical.Error == null ? Technical : null, Holding);
                ViewData["Title"] = $"{SelectedSymbol} · Análisis fundamental";
                return;
            }

            if (!string.IsNullOrWhiteSpace(group))
            {
                SelectedGroup = group;
                ListTitle = group;
                ListSymbols = AssetCatalog.All.Where(a => a.Group == group && a.HasFundamentals).Select(a => a.Symbol).ToList();
            }
            var mine = await PortfolioHoldings.LoadAsync(_iol, token);
            Holdings = mine.ToDictionary(k => k.Key, v => v.Value.Holding);
            if (SelectedGroup == null)
            {
                ListTitle = "Mi portafolio";
                ListSymbols = mine.Values.Where(i => i.Asset.HasFundamentals)
                    .OrderByDescending(i => i.Holding.Valorizado).Select(i => i.Asset.Symbol).ToList();
            }
        }

        /// <summary>Una fila de la tabla. Usa el precio de la caché técnica si está, para no gastar otro cupo.</summary>
        public async Task<IActionResult> OnGetRowAsync(string symbol)
        {
            var r = await _fa.AnalyzeAsync(symbol, null, withStatements: false);
            return new JsonResult(new { report = r, quotaUsed = _fa.QuotaUsedToday, quotaLimit = _fa.QuotaPerDay });
        }
    }
}
