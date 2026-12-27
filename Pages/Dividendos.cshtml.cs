using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Calendario de cobros del portafolio: dividendos de CEDEARs y acciones, y renta y amortización de bonos.</summary>
    public class DividendosModel : PageModel
    {
        private readonly IolClient _iol;
        private readonly MarketQuotesService _mkt;
        private readonly DividendService _div;

        public DividendosModel(IolClient iol, MarketQuotesService mkt, DividendService div) { _iol = iol; _mkt = mkt; _div = div; }

        /// <summary>Retención en EE.UU. sobre dividendos de CEDEARs para inversores del exterior.</summary>
        public const decimal RetencionUsa = 0.30m;

        public class Fila
        {
            public string Simbolo { get; set; } = "";
            public string Nombre { get; set; } = "";
            public string Tipo { get; set; } = "";       // cedear | accion | bono
            public string Moneda { get; set; } = "USD";
            public decimal Unidades { get; set; }        // acciones equivalentes (CEDEAR), acciones (BYMA) o nominales (bono)
            public DividendService.Info? Info { get; set; }
            public decimal CobroAnual { get; set; }      // bruto, en Moneda
            public decimal? Rendimiento { get; set; }
            public DateTime? ProximaFecha { get; set; }
            public decimal? ProximoCobro { get; set; }
            public bool ProximoEstimado { get; set; }
            public string? Nota { get; set; }
        }

        public record Evento(DateTime Fecha, string Simbolo, string Tipo, string Moneda, decimal Monto, bool Estimado, string Detalle);

        public List<Fila> Filas { get; } = new();
        public List<Fila> SinDividendos { get; } = new();
        public List<Evento> Calendario { get; } = new();
        public decimal? Mep { get; private set; }
        public bool SinCartera { get; private set; }
        public int SinDatos { get; private set; }

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "Calendario de cobros";
            try { Mep = (await _mkt.GetAsync()).Mep; } catch { }
            var items = await PortfolioSource.LoadAsync(HttpContext, _iol, _mkt);
            if (items == null || items.Count == 0) { SinCartera = true; return; }

            var hoy = Clock.ArgentinaNow.Date;
            var hasta = hoy.AddMonths(12);
            var tareas = new List<Task<Fila?>>();
            using var sem = new SemaphoreSlim(6);

            foreach (var a in items)
            {
                var sym = (a.titulo?.simbolo ?? "").ToUpperInvariant();
                var tipo = (a.titulo?.tipo ?? "").ToLowerInvariant();

                // Bonos del canje: flujo de fondos exacto
                var bono = BondCatalog.Find(sym.EndsWith("D") || sym.EndsWith("C") ? sym[..^1] : sym) ?? BondCatalog.Find(sym);
                if (bono != null)
                {
                    var vn = a.cantidad;
                    var flujos = BondCatalog.Flujos(bono).Where(f => f.Fecha > hoy && f.Fecha <= hasta).ToList();
                    var fila = new Fila { Simbolo = sym, Nombre = bono.Nombre, Tipo = "bono", Moneda = "USD", Unidades = vn };
                    foreach (var f in flujos)
                        Calendario.Add(new Evento(f.Fecha, bono.Ticker, "bono", "USD", f.Total * vn / 100, false, f.Amortizacion > 0 ? "renta y amortización" : "renta"));
                    fila.CobroAnual = flujos.Sum(f => f.Total) * vn / 100;
                    var prox = flujos.FirstOrDefault();
                    if (prox != null) { fila.ProximaFecha = prox.Fecha; fila.ProximoCobro = prox.Total * vn / 100; }
                    if (a.valorizado > 0 && Mep is > 0)
                    {
                        var rend = flujos.Sum(f => f.Renta) * vn / 100 / (a.valorizado / Mep.Value) * 100;
                        if (rend is > 0 and < 40) fila.Rendimiento = Math.Round(rend, 2);   // fuera de rango: la valuación no es comparable
                    }
                    fila.Nota = "Renta y amortización según el cronograma oficial.";
                    Filas.Add(fila);
                    continue;
                }

                var asset = AssetCatalog.FromIol(sym, a.titulo?.tipo);
                if (asset == null || asset.IsCrypto) continue;
                bool local = tipo.Contains("accion");
                var yahoo = local ? sym + ".BA" : (asset.UsTicker ?? asset.TwelveDataSymbol ?? sym).Replace('.', '-');
                var valorizado = a.valorizado; var cantidad = a.cantidad;
                tareas.Add(Task.Run(async () =>
                {
                    await sem.WaitAsync();
                    try
                    {
                        var info = await _div.GetAsync(yahoo);
                        var f = new Fila { Simbolo = sym, Nombre = asset.Name, Tipo = local ? "accion" : "cedear", Info = info, Moneda = local ? "ARS" : "USD" };
                        if (info == null) return f;
                        if (local) f.Unidades = cantidad;
                        else if (info.Precio is > 0 && Mep is > 0) f.Unidades = valorizado / Mep.Value / info.Precio.Value;
                        f.Rendimiento = info.Rendimiento;
                        f.CobroAnual = info.Anual * f.Unidades;
                        f.ProximaFecha = info.ProximaEx; f.ProximoEstimado = info.Estimado;
                        if (info.ProximoMonto is decimal pm) f.ProximoCobro = pm * f.Unidades;
                        return f;
                    }
                    finally { sem.Release(); }
                }));
            }

            foreach (var f in await Task.WhenAll(tareas))
            {
                if (f == null) continue;
                if (f.Info == null) { SinDatos++; SinDividendos.Add(f); continue; }
                if (f.Info.Anual <= 0 && f.Info.Anunciado == null) { SinDividendos.Add(f); continue; }
                Filas.Add(f);
                foreach (var p in DividendService.Proyeccion(f.Info, hoy, hasta).Where(p => (p.Pago_ ?? p.Ex.AddDays(21)) <= hasta))
                    Calendario.Add(new Evento(p.Pago_ ?? p.Ex.AddDays(21), f.Simbolo, f.Tipo, f.Moneda, p.Monto * f.Unidades, !p.Anunciado,
                        $"fecha ex {p.Ex:dd/MM}{(p.Anunciado ? "" : " (estimada)")}"));
            }
            Filas.Sort((x, y) => (x.ProximaFecha ?? DateTime.MaxValue).CompareTo(y.ProximaFecha ?? DateTime.MaxValue));
            Calendario.Sort((x, y) => x.Fecha.CompareTo(y.Fecha));
        }

        /// <summary>Lo que llega a la cuenta: los CEDEARs pagan con la retención de EE.UU. ya descontada.</summary>
        public static decimal Neto(string tipo, decimal bruto) => tipo == "cedear" ? bruto * (1 - RetencionUsa) : bruto;
    }
}
