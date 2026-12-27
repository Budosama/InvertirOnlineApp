using InvertirOnlineApp.Services.Analysis;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Precios de los Bonares y Globales desde el panel de títulos públicos de IOL (una sola consulta).
    /// Usa la especie en dólares MEP (sufijo D). Si no viene, pasa el precio en pesos a dólares con el MEP.
    /// Se guarda 5 minutos.
    /// </summary>
    public class BondQuotesService
    {
        private readonly IolService _iol;
        private readonly DataCache _cache;
        private readonly MarketQuotesService _quotes;
        private readonly ILogger<BondQuotesService> _log;

        public BondQuotesService(IolService iol, DataCache cache, MarketQuotesService quotes, ILogger<BondQuotesService> log)
        {
            _iol = iol; _cache = cache; _quotes = quotes; _log = log;
        }

        public class Quote
        {
            public string Ticker { get; set; } = "";
            public decimal PrecioUsd { get; set; }
            public decimal? PrecioArs { get; set; }
            public decimal? Variacion { get; set; }
            public bool Convertido { get; set; }   // calculado desde pesos con el MEP
        }

        public class Snapshot
        {
            public List<Quote> Quotes { get; set; } = new();
            public DateTime? AsOfUtc { get; set; }
            public bool Stale { get; set; }
        }

        public async Task<Snapshot> GetAsync(string? accessToken)
        {
            // Sin token (modo demo o sesión vencida) solo sirve lo que haya guardado
            if (string.IsNullOrEmpty(accessToken))
            {
                var cached = _cache.Peek<Snapshot>("bonos_cotizaciones").Value;
                if (cached != null) cached.Stale = true;
                return cached ?? new Snapshot();
            }
            var r = await _cache.GetOrCreateAsync("bonos_cotizaciones", TimeSpan.FromMinutes(5), () => FetchAsync(accessToken));
            var s = r.Value ?? new Snapshot();
            s.Stale = r.Stale;
            return s;
        }

        private async Task<Snapshot?> FetchAsync(string token)
        {
            try
            {
                var panel = await _iol.GetCotizacionesAsync("titulosPublicos", "argentina", token);
                if (panel == null || panel.Count == 0) return null;
                var by = panel.Where(t => !string.IsNullOrEmpty(t.simbolo)).GroupBy(t => t.simbolo.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First());
                decimal? mep = null;
                try { mep = (await _quotes.GetAsync()).Mep; } catch { }
                var snap = new Snapshot { AsOfUtc = DateTime.UtcNow };
                foreach (var b in BondCatalog.All)
                {
                    by.TryGetValue(b.Ticker, out var ars);
                    by.TryGetValue(b.Ticker + "D", out var usd);
                    var q = new Quote { Ticker = b.Ticker, PrecioArs = ars?.ultimoPrecio is > 0 ? ars.ultimoPrecio : null, Variacion = (usd ?? ars)?.variacionPorcentual };
                    if (usd?.ultimoPrecio is > 0) q.PrecioUsd = usd.ultimoPrecio.Value;
                    else if (q.PrecioArs is decimal pa && mep is > 0) { q.PrecioUsd = Math.Round(pa / mep.Value, 2); q.Convertido = true; }
                    if (q.PrecioUsd > 0) snap.Quotes.Add(q);
                }
                return snap.Quotes.Count > 0 ? snap : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "No se pudieron traer los precios de los bonos");
                return null;
            }
        }
    }
}
