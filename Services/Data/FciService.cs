using System.Globalization;
using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Fondos comunes de inversión (valor de cuotaparte diario publicado por la CAFCI vía argentinadatos.com)
    /// y tasas de cauciones. Calcula el rendimiento de cada fondo en 30, 90 y 365 días comparando cuotapartes.
    /// </summary>
    public class FciService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<FciService> _log;
        private const string Base = "https://api.argentinadatos.com/v1/finanzas";

        public FciService(HttpClient http, DataCache cache, ILogger<FciService> log)
        {
            _http = http; _cache = cache; _log = log;
        }

        public record Categoria(string Id, string Nombre, string Descripcion);

        public static readonly IReadOnlyList<Categoria> Categorias = new List<Categoria>
        {
            new("mercadoDinero", "Money market", "Liquidez inmediata (rescate en el día). Invierten en plazos fijos, cauciones y cuentas remuneradas. Reemplazan a la caja de ahorro."),
            new("rentaFija", "Renta fija", "Bonos, letras y obligaciones negociables. Rinden algo más que un money market, con algo de volatilidad y rescate en 24 a 48 h."),
            new("rentaMixta", "Renta mixta", "Combinan bonos y acciones. Más rendimiento esperado y más altibajos."),
            new("rentaVariable", "Renta variable", "Acciones argentinas o del exterior. Para horizontes de más de dos o tres años."),
        };

        public class Fondo
        {
            public string Nombre { get; set; } = "";
            public string Categoria { get; set; } = "";
            public string? Horizonte { get; set; }
            public bool EnDolares { get; set; }
            public decimal Vcp { get; set; }
            public decimal? Patrimonio { get; set; }
            public DateTime Fecha { get; set; }
            public decimal? R30 { get; set; }
            public decimal? R90 { get; set; }
            public decimal? R365 { get; set; }
            /// <summary>Tasa nominal anual equivalente al rendimiento de los últimos 30 días.</summary>
            public decimal? Tna30 { get; set; }
            /// <summary>Tasa efectiva anual equivalente al rendimiento de los últimos 30 días.</summary>
            public decimal? Tea30 { get; set; }
        }

        public class Caucion
        {
            public int Plazo { get; set; }
            public decimal Tasa { get; set; }
            public decimal? Min { get; set; }
            public decimal? Max { get; set; }
            public decimal? Monto { get; set; }
            public DateTime? Fecha { get; set; }
        }

        public class Snapshot
        {
            public List<Fondo> Fondos { get; set; } = new();
            public DateTime? FechaDatos { get; set; }
            public bool Stale { get; set; }
        }

        public async Task<Snapshot> GetFondosAsync()
        {
            var r = await _cache.GetOrCreateAsync("fci_rendimientos", TimeSpan.FromHours(6), FetchFondosAsync);
            var s = r.Value ?? new Snapshot();
            s.Stale = r.Stale;
            return s;
        }

        public async Task<(List<Caucion> Pesos, List<Caucion> Dolares, bool Stale)> GetCaucionesAsync()
        {
            var ars = _cache.GetOrCreateAsync("cauciones_ars", TimeSpan.FromMinutes(30), () => FetchCaucionesAsync("ars"));
            var usd = _cache.GetOrCreateAsync("cauciones_usd", TimeSpan.FromMinutes(30), () => FetchCaucionesAsync("usd"));
            await Task.WhenAll(ars, usd);
            return (ars.Result.Value ?? new(), usd.Result.Value ?? new(), ars.Result.Stale || usd.Result.Stale);
        }

        // ---------------- Fondos ----------------

        private record Raw(string Fondo, string? Horizonte, DateTime Fecha, decimal Vcp, decimal? Patrimonio);

        private async Task<Snapshot?> FetchFondosAsync()
        {
            var hoy = Clock.ArgentinaNow.Date;
            var porCat = await Task.WhenAll(Categorias.Select(async cat =>
            {
                var ultimo = await GetListAsync($"{Base}/fci/{cat.Id}/ultimo");
                if (ultimo == null || ultimo.Count == 0) return (cat, new List<Fondo>());
                var fecha = ultimo.GroupBy(x => x.Fecha.Date).OrderByDescending(g => g.Count()).First().Key;
                var t30 = NearestAsync(cat.Id, fecha.AddDays(-30));
                var t90 = NearestAsync(cat.Id, fecha.AddDays(-90));
                var t365 = NearestAsync(cat.Id, fecha.AddDays(-365));
                await Task.WhenAll(t30, t90, t365);
                var d30 = Index(t30.Result); var d90 = Index(t90.Result); var d365 = Index(t365.Result);

                var list = new List<Fondo>();
                foreach (var f in ultimo)
                {
                    if (f.Vcp <= 0 || (hoy - f.Fecha.Date).TotalDays > 10) continue;
                    var fo = new Fondo
                    {
                        Nombre = f.Fondo, Categoria = cat.Id, Horizonte = f.Horizonte, Vcp = f.Vcp, Patrimonio = f.Patrimonio, Fecha = f.Fecha,
                        EnDolares = EsDolar(f.Fondo),
                    };
                    fo.R30 = Ret(f, d30); fo.R90 = Ret(f, d90); fo.R365 = Ret(f, d365);
                    if (fo.R30 is decimal r && d30.TryGetValue(Key(f.Fondo), out var p30))
                    {
                        var dias = Math.Max(1, (f.Fecha.Date - p30.Fecha.Date).Days);
                        fo.Tna30 = Math.Round(r * 365m / dias, 2);
                        fo.Tea30 = Math.Round((decimal)(Math.Pow(1 + (double)r / 100, 365.0 / dias) - 1) * 100, 2);
                        // valores imposibles: cambio de cuotaparte, error de carga
                        if (Math.Abs(r) > 40 * dias / 30m) { fo.R30 = null; fo.Tna30 = null; fo.Tea30 = null; }
                    }
                    list.Add(fo);
                }
                return (cat, list);
            }));

            var snap = new Snapshot { Fondos = porCat.SelectMany(x => x.Item2).ToList() };
            if (snap.Fondos.Count == 0) return null;
            snap.FechaDatos = snap.Fondos.GroupBy(x => x.Fecha.Date).OrderByDescending(g => g.Count()).First().Key;
            return snap;
        }

        private static string Key(string s) => s.Trim().ToUpperInvariant();
        private static Dictionary<string, Raw> Index(List<Raw>? l) =>
            (l ?? new()).Where(x => x.Vcp > 0).GroupBy(x => Key(x.Fondo)).ToDictionary(g => g.Key, g => g.First());

        private static decimal? Ret(Raw now, Dictionary<string, Raw> past)
        {
            if (!past.TryGetValue(Key(now.Fondo), out var p) || p.Vcp <= 0) return null;
            var r = (now.Vcp / p.Vcp - 1) * 100;
            return Math.Round(r, 2);
        }

        public static bool EsDolar(string nombre)
        {
            var n = " " + nombre.ToUpperInvariant().Replace(".", " ").Replace("-", " ") + " ";
            return n.Contains("DÓLAR") || n.Contains("DOLAR") || n.Contains(" USD ") || n.Contains(" U$S ") || n.Contains(" US$ ") || n.Contains(" DLS ") || n.Contains("DOLLAR");
        }

        /// <summary>Busca la fecha hábil más cercana hacia atrás (feriados, fines de semana).</summary>
        private async Task<List<Raw>?> NearestAsync(string cat, DateTime fecha)
        {
            for (int i = 0; i < 5; i++)
            {
                var d = fecha.AddDays(-i);
                if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
                var l = await GetListAsync($"{Base}/fci/{cat}/{d:yyyy/MM/dd}");
                if (l is { Count: > 0 }) return l;
            }
            return null;
        }

        private async Task<List<Raw>?> GetListAsync(string url)
        {
            try
            {
                using var resp = await _http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
                var list = new List<Raw>();
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    var nombre = Str(e, "fondo");
                    var vcp = Num(e, "vcp");
                    if (string.IsNullOrWhiteSpace(nombre) || vcp is not > 0) continue;
                    DateTime.TryParse(Str(e, "fecha"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var fe);
                    list.Add(new Raw(nombre.Trim(), Str(e, "horizonte"), fe, vcp.Value, Num(e, "patrimonio")));
                }
                return list;
            }
            catch (Exception ex)
            {
                _log.LogInformation("FCI {Url}: {Msg}", url, ex.Message);
                return null;
            }
        }

        // ---------------- Cauciones ----------------

        private async Task<List<Caucion>?> FetchCaucionesAsync(string moneda)
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync($"{Base}/cauciones/{moneda}"));
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
                var list = new List<Caucion>();
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    var plazo = Num(e, "plazo"); var tasa = Num(e, "tasaActual");
                    if (plazo is not > 0 || tasa is not > 0) continue;
                    DateTime? fe = DateTime.TryParse(Str(e, "fechaOperacion"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
                    list.Add(new Caucion
                    {
                        Plazo = (int)plazo.Value, Tasa = Pct(tasa.Value), Min = Num(e, "tasaMinDia") is decimal mn ? Pct(mn) : null,
                        Max = Num(e, "tasaMaxDia") is decimal mx ? Pct(mx) : null, Monto = Num(e, "montoContado"), Fecha = fe,
                    });
                }
                if (list.Count == 0) return null;
                // Si vienen varios días, quedarse con el último por plazo
                return list.GroupBy(x => x.Plazo).Select(g => g.OrderByDescending(x => x.Fecha).First()).OrderBy(x => x.Plazo).ToList();
            }
            catch (Exception ex)
            {
                _log.LogInformation("Cauciones {Moneda}: {Msg}", moneda, ex.Message);
                return null;
            }
        }

        /// <summary>La fuente da las tasas en porcentaje nominal anual (21,1 = 21,1 % TNA).</summary>
        private static decimal Pct(decimal v) => v;

        private static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        private static decimal? Num(JsonElement e, string p)
        {
            if (!e.TryGetProperty(p, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDecimal();
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            return null;
        }
    }
}
