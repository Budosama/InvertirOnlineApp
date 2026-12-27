using System.Text.RegularExpressions;
using InvertirOnlineApp.Services;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>FCI por categoría y moneda, ordenados por rendimiento, contra el plazo fijo y las cauciones.</summary>
    public class FondosModel : PageModel
    {
        private readonly FciService _fci;
        private readonly BancoInfoService _bancos;

        public FondosModel(FciService fci, BancoInfoService bancos) { _fci = fci; _bancos = bancos; }

        public string Cat { get; private set; } = "mercadoDinero";
        public bool Usd { get; private set; }
        public string Orden { get; private set; } = "r30";
        public FciService.Categoria Categoria => FciService.Categorias.First(c => c.Id == Cat);
        public List<Fila> Filas { get; } = new();
        public Dictionary<string, (int Pesos, int Dolares)> Conteo { get; } = new();
        public DateTime? FechaDatos { get; private set; }
        public bool Stale { get; private set; }
        public decimal? PlazoFijoTna { get; private set; }
        public string? PlazoFijoBanco { get; private set; }
        public List<FciService.Caucion> CaucionesPesos { get; private set; } = new();
        public List<FciService.Caucion> CaucionesDolares { get; private set; } = new();
        public InvestorProfile? Perfil { get; private set; }

        public class Fila
        {
            public required FciService.Fondo F { get; init; }
            public string Base { get; init; } = "";
            public string? Clase { get; init; }
            public decimal PatrimonioTotal { get; init; }
            public int Clases { get; init; }
        }

        private static readonly Regex ClaseRx = new(@"\s*-\s*Clase\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public async Task OnGetAsync(string? cat, string? moneda, string? orden)
        {
            ViewData["Title"] = "Fondos comunes y cauciones";
            if (cat != null && FciService.Categorias.Any(c => c.Id == cat)) Cat = cat;
            Usd = string.Equals(moneda, "usd", StringComparison.OrdinalIgnoreCase);
            if (orden is "r90" or "r365" or "patrimonio") Orden = orden;
            Perfil = InvestorProfile.Read(Request);

            var fTask = _fci.GetFondosAsync();
            var cTask = _fci.GetCaucionesAsync();
            var bTask = _bancos.GetBancoInfoAsync();
            await Task.WhenAll(fTask, cTask, bTask);

            var snap = fTask.Result;
            Stale = snap.Stale || cTask.Result.Stale;
            FechaDatos = snap.FechaDatos;
            (CaucionesPesos, CaucionesDolares, _) = cTask.Result;
            var mejor = bTask.Result.FirstOrDefault(b => b.tnaClientes > 0);
            if (mejor != null) { PlazoFijoTna = Math.Round((decimal)mejor.tnaClientes!.Value * 100, 2); PlazoFijoBanco = mejor.entidad; }

            // Agrupa las clases de un mismo fondo y se queda con la que más rindió; descarta fondos chicos.
            var agrupados = snap.Fondos
                .GroupBy(f => (f.Categoria, f.EnDolares, Base: ClaseRx.Replace(f.Nombre, "").Trim()))
                .Select(g =>
                {
                    var best = g.OrderByDescending(x => x.R30 ?? decimal.MinValue).First();
                    var m = ClaseRx.Match(best.Nombre);
                    return new Fila
                    {
                        F = best, Base = g.Key.Base, Clase = m.Success ? m.Groups[1].Value.Trim() : null,
                        PatrimonioTotal = g.Sum(x => x.Patrimonio ?? 0), Clases = g.Count(),
                    };
                })
                .Where(x => x.PatrimonioTotal >= (x.F.EnDolares ? 2_000_000m : 2_000_000_000m))
                .ToList();

            foreach (var c in FciService.Categorias)
                Conteo[c.Id] = (agrupados.Count(x => x.F.Categoria == c.Id && !x.F.EnDolares), agrupados.Count(x => x.F.Categoria == c.Id && x.F.EnDolares));

            var sel = agrupados.Where(x => x.F.Categoria == Cat && x.F.EnDolares == Usd);
            sel = Orden switch
            {
                "r90" => sel.OrderByDescending(x => x.F.R90 ?? decimal.MinValue),
                "r365" => sel.OrderByDescending(x => x.F.R365 ?? decimal.MinValue),
                "patrimonio" => sel.OrderByDescending(x => x.PatrimonioTotal),
                _ => sel.OrderByDescending(x => x.F.R30 ?? decimal.MinValue),
            };
            Filas.AddRange(sel);
        }

        /// <summary>Qué tipo de fondo encaja con el perfil del usuario.</summary>
        public string? Sugerencia()
        {
            if (Perfil == null) return null;
            var p = Perfil.Objetivos.Perfil;
            return (p, Perfil.Horizonte) switch
            {
                (_, "corto") => "Como vas a necesitar la plata en menos de un año, lo que mejor encaja son los money market (rescate en el día) y los de renta fija de corto plazo (T+1).",
                ("Conservador", _) => "Para tu perfil conservador: money market para la liquidez y renta fija de corto plazo para lo que no vas a tocar en unos meses.",
                ("Moderado", _) => "Para tu perfil moderado: renta fija como base, y una parte en renta mixta si tu horizonte es de más de un año.",
                _ => "Para tu perfil agresivo, los fondos de renta variable o mixta pueden complementar las acciones que ya tenés; usá money market solo para la liquidez.",
            };
        }
    }
}
