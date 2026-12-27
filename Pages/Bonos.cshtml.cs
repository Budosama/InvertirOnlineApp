using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Bonares y Globales: TIR, duration, paridad y flujo de fondos con precios de IOL.</summary>
    public class BonosModel : PageModel
    {
        private readonly BondQuotesService _quotes;
        private readonly IolClient _iol;
        private readonly MarketQuotesService _mkt;

        public BonosModel(BondQuotesService quotes, IolClient iol, MarketQuotesService mkt) { _quotes = quotes; _iol = iol; _mkt = mkt; }

        public List<(BondMath.Result R, BondQuotesService.Quote Q)> Filas { get; } = new();
        public List<BondCatalog.Bond> SinPrecio { get; } = new();
        public (BondMath.Result R, BondQuotesService.Quote Q)? Detalle { get; private set; }
        public BondCatalog.Bond? BonoSel { get; private set; }
        public DateTime Liquidacion { get; private set; }
        public DateTime? AsOf { get; private set; }
        public bool Stale { get; private set; }
        public HashSet<string> EnCartera { get; } = new(StringComparer.OrdinalIgnoreCase);
        public decimal? Mep { get; private set; }

        public async Task OnGetAsync(string? t)
        {
            ViewData["Title"] = "Bonos en dólares";
            var token = await _iol.GetAccessTokenAsync(HttpContext);
            var snapTask = _quotes.GetAsync(token);
            var cartTask = PortfolioSource.LoadAsync(HttpContext, _iol);
            try { Mep = (await _mkt.GetAsync()).Mep; } catch { }
            var snap = await snapTask;
            Stale = snap.Stale;
            AsOf = snap.AsOfUtc is DateTime u ? Clock.ToArgentina(u) : null;
            Liquidacion = BondMath.Settlement(Clock.ArgentinaNow);
            try
            {
                foreach (var a in await cartTask ?? new())
                {
                    var s = (a.titulo?.simbolo ?? "").ToUpperInvariant().TrimEnd('D', 'C');
                    if (BondCatalog.Find(s) != null) EnCartera.Add(s);
                }
            }
            catch { }

            foreach (var b in BondCatalog.All)
            {
                var q = snap.Quotes.FirstOrDefault(x => x.Ticker == b.Ticker);
                if (q == null) { SinPrecio.Add(b); continue; }
                Filas.Add((BondMath.Analyze(b, q.PrecioUsd, Liquidacion), q));
            }

            if (!string.IsNullOrEmpty(t) && BondCatalog.Find(t) is { } sel)
            {
                BonoSel = sel;
                ViewData["Title"] = $"{sel.Ticker}: {sel.Nombre}";
                var f = Filas.FirstOrDefault(x => x.R.Bond.Ticker == sel.Ticker);
                if (f.R != null) Detalle = f;
            }
        }
    }
}
