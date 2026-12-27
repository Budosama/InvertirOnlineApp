using System.Text.Json;
using System.Text.RegularExpressions;
using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Último precio de acciones, CEDEARs y bonos (IOL), criptomonedas y dólares, para las alertas.
    /// Cada precio de IOL se guarda 1 minuto, así varias pestañas o usuarios no repiten consultas.
    /// </summary>
    public class PriceLookupService
    {
        private readonly IolService _iolSvc;
        private readonly IolClient _iol;
        private readonly DataCache _cache;
        private readonly CryptoDataService _crypto;
        private readonly MarketQuotesService _mkt;
        private static readonly Regex Sym = new(@"^[A-Z0-9]{1,10}$", RegexOptions.Compiled);

        public PriceLookupService(IolService iolSvc, IolClient iol, DataCache cache, CryptoDataService crypto, MarketQuotesService mkt)
        {
            _iolSvc = iolSvc; _iol = iol; _cache = cache; _crypto = crypto; _mkt = mkt;
        }

        public class Precio
        {
            public decimal? P { get; set; }
            public decimal? Var { get; set; }
            public string Moneda { get; set; } = "ARS";
        }

        public async Task<object> GetAsync(HttpContext ctx, string? iolCsv, string? criptoCsv)
        {
            var iolSyms = Parse(iolCsv, 15);
            var criptos = Parse(criptoCsv, 10);
            var result = new Dictionary<string, Precio>();
            var cr = new Dictionary<string, decimal?>();

            var demo = ctx.Session.GetString("IsDemo") == "true";
            var token = demo ? null : await _iol.GetAccessTokenAsync(ctx);
            List<Activo>? demoItems = null;
            if (demo && iolSyms.Count > 0) demoItems = await PortfolioSource.LoadAsync(ctx, _iol);

            var tIol = iolSyms.Select(async s =>
            {
                if (demo)
                {
                    var a = demoItems?.FirstOrDefault(x => string.Equals(x.titulo?.simbolo, s, StringComparison.OrdinalIgnoreCase));
                    var cached = _cache.Peek<Precio>("px_" + s).Value;
                    return (s, cached ?? (a != null ? new Precio { P = a.ultimoPrecio, Var = a.variacionDiaria, Moneda = PortfolioCurrency.EsDolar(a) ? "USD" : "ARS" } : null));
                }
                if (string.IsNullOrEmpty(token)) return (s, (Precio?)null);
                var r = await _cache.GetOrCreateAsync("px_" + s, TimeSpan.FromMinutes(1), async () =>
                {
                    var d = await _iolSvc.GetCotizacionesDetalleAsync("bCBA", s, token);
                    return d?.ultimoPrecio is > 0 ? new Precio { P = d.ultimoPrecio, Var = d.variacion, Moneda = (d.moneda ?? "").Contains("olar", StringComparison.OrdinalIgnoreCase) ? "USD" : "ARS" } : null;
                });
                return (s, r.Value);
            });
            var tCr = criptos.Select(async s =>
            {
                var coin = CryptoDataService.Find(s);
                return (s, coin == null ? null : await _crypto.GetLastAsync(coin));
            });

            object? dolar = null;
            try
            {
                var m = await _mkt.GetAsync();
                decimal? V(string casa) => m.Dolares.FirstOrDefault(d => d.Casa == casa)?.Venta;
                dolar = new { mep = V("bolsa") ?? m.Mep, ccl = V("contadoconliqui"), blue = V("blue"), oficial = V("oficial") };
            }
            catch { }

            foreach (var (s, p) in await Task.WhenAll(tIol)) if (p != null) result[s] = p;
            foreach (var (s, p) in await Task.WhenAll(tCr)) cr[s] = p;
            return new { iol = result, cripto = cr, dolar, asOf = DateTime.UtcNow };
        }

        private static List<string> Parse(string? csv, int max) =>
            (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.ToUpperInvariant()).Where(x => Sym.IsMatch(x)).Distinct().Take(max).ToList();
    }
}
