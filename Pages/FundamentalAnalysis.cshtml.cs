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
        /// <summary>ETFs y cripto del portafolio: son fondos, no empresas, así que no tienen balances.</summary>
        public List<string> FondosSinBalance { get; set; } = new();

        public bool AnalystsEnabled => _fa.AnalystsEnabled;
        public int AnalystQuotaUsed => _fa.AnalystQuotaUsed;
        public int AnalystQuotaLimit => _fa.AnalystQuotaLimit;
        public bool SecUserAgentConfigured => _fa.SecUserAgentConfigured;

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
                Report = await _fa.AnalyzeAsync(SelectedSymbol, token, includeAnalysts: true);
                var holdings = await PortfolioHoldings.LoadAsync(_iol, token, HttpContext.RequestServices.GetService<MarketQuotesService>());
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
            var mine = await PortfolioHoldings.LoadAsync(_iol, token, HttpContext.RequestServices.GetService<MarketQuotesService>());
            Holdings = mine.ToDictionary(k => k.Key, v => v.Value.Holding);
            if (SelectedGroup == null)
            {
                ListTitle = "Mi portafolio";
                ListSymbols = mine.Values.Where(i => i.Asset.HasFundamentals)
                    .OrderByDescending(i => i.Holding.Valorizado).Select(i => i.Asset.Symbol).ToList();
                FondosSinBalance = mine.Values.Where(i => i.Asset.IsEtf || i.Asset.IsCrypto)
                    .OrderByDescending(i => i.Holding.Valorizado).Select(i => i.Asset.Symbol).ToList();
            }
        }

        /// <summary>Una fila de la tabla: balances de la SEC + precio (sin gastar cupo de Alpha Vantage).</summary>
        public async Task<IActionResult> OnGetRowAsync(string symbol)
        {
            var token = await _iol.GetAccessTokenAsync(HttpContext);
            var r = await _fa.AnalyzeAsync(symbol, token, includeAnalysts: false);
            return new JsonResult(new { report = r });
        }
    }
}
