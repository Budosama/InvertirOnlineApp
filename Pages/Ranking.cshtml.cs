using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>
    /// Ranking fundamental por sector: puntúa el negocio de cada empresa con sus balances de la SEC
    /// (sin cupo diario) y muestra las mejores de cada sector. El navegador pide las empresas de a una.
    /// </summary>
    public class RankingModel : PageModel
    {
        private readonly FundamentalAnalysisService _fa;

        public RankingModel(FundamentalAnalysisService fa) => _fa = fa;

        public IReadOnlyList<ScreenerUniverse.Entry> Universe => ScreenerUniverse.All;
        public IReadOnlyList<string> Sectors => ScreenerUniverse.Sectors;
        public bool SecUserAgentConfigured => _fa.SecUserAgentConfigured;

        public void OnGet() => ViewData["Title"] = "Ranking por sector";

        public async Task<IActionResult> OnGetScoreAsync(string symbol)
        {
            var e = ScreenerUniverse.Find(symbol ?? "");
            if (e == null) return NotFound();
            var res = await _fa.AnalyzeForRankingAsync(ScreenerUniverse.ToAsset(e));
            var r = res.Business;
            int? P(string name) => r.Pillars.FirstOrDefault(p => p.Name == name)?.Score;
            var v = res.Valued;
            return new JsonResult(new
            {
                symbol = e.Symbol,
                name = e.Name,
                sector = e.Sector,
                error = r.Error,
                score = r.Error == null ? r.Score : (int?)null,
                confidence = r.Confidence,
                verdict = r.Verdict,
                tone = r.VerdictTone,
                calidad = P("Calidad"),
                crecimiento = P("Crecimiento"),
                salud = P("Salud financiera"),
                accionista = P("Accionista"),
                roe = r.Roe,
                netMargin = r.NetMargin,
                revCagr = r.RevenueCagr3Y ?? r.RevenueGrowth,
                debtToEquity = r.DebtToEquity,
                netCash = r.NetCash,
                valuation = v == null || !v.ValuationReliable ? null : new
                {
                    label = v.FairValueUncertain ? "Incierta" : v.ValuationLabel,
                    upside = v.FairValueUncertain ? null : v.Upside,
                    pe = v.TrailingPE,
                },
                asOf = r.AsOfUtc,
            });
        }
    }
}
