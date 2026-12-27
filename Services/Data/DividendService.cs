using System.Globalization;
using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Dividendos por acción: historial de Yahoo Finance (fecha ex y monto, 5 años) y, si responde,
    /// las fechas ya anunciadas de Nasdaq (fecha ex, fecha de pago). Con eso estima la frecuencia,
    /// el dividendo anual y la próxima fecha. Se guarda 12 horas.
    /// </summary>
    public class DividendService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<DividendService> _log;

        public DividendService(HttpClient http, DataCache cache, ILogger<DividendService> log)
        {
            _http = http; _cache = cache; _log = log;
            _http.DefaultRequestHeaders.UserAgent.Clear();
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        }

        public record Pago(DateTime Ex, DateTime? Pago_, decimal Monto, bool Anunciado);

        public class Info
        {
            public string Symbol { get; set; } = "";
            public string Moneda { get; set; } = "USD";
            public decimal? Precio { get; set; }
            public List<Pago> Historial { get; set; } = new();   // más reciente primero
            public Pago? Anunciado { get; set; }                  // próximo pago ya declarado (fecha ex futura)
            public int Frecuencia { get; set; }                   // pagos por año (0 = no paga o irregular)
            public decimal Anual { get; set; }                    // suma de los últimos 12 meses
            public decimal? Rendimiento { get; set; }             // anual / precio, %
            public DateTime? ProximaEx { get; set; }
            public decimal? ProximoMonto { get; set; }
            public bool Estimado { get; set; }
            public bool Irregular { get; set; }
            public string Fuente { get; set; } = "";
        }

        /// <param name="yahooSymbol">Ticker de Yahoo: KO, BRK-B, o GGAL.BA para acciones de BYMA.</param>
        public async Task<Info?> GetAsync(string yahooSymbol)
        {
            var r = await _cache.GetOrCreateAsync($"div_{yahooSymbol.Replace('.', '_')}", TimeSpan.FromHours(12), () => FetchAsync(yahooSymbol));
            if (r.Value != null) Derive(r.Value);   // la próxima fecha depende del día de hoy, no del día en que se guardó
            return r.Value;
        }

        private async Task<Info?> FetchAsync(string sym)
        {
            var yahoo = await YahooAsync(sym);
            if (yahoo == null) return null;
            if (!sym.EndsWith(".BA"))
            {
                var nd = await NasdaqAsync(sym);
                if (nd != null)
                {
                    // Completa fechas de pago y agrega lo ya anunciado que Yahoo todavía no tiene
                    foreach (var p in nd)
                    {
                        var i = yahoo.Historial.FindIndex(h => Math.Abs((h.Ex - p.Ex).TotalDays) <= 3);
                        if (i >= 0) yahoo.Historial[i] = yahoo.Historial[i] with { Pago_ = p.Pago_ };
                        else if (p.Ex > yahoo.Historial.FirstOrDefault()?.Ex) yahoo.Historial.Insert(0, p);
                    }
                    yahoo.Fuente = "Yahoo Finance y Nasdaq";
                }
            }
            Derive(yahoo);
            return yahoo;
        }

        /// <summary>Frecuencia, dividendo anual, rendimiento y próxima fecha estimada.</summary>
        public static void Derive(Info info, DateTime? today = null)
        {
            var hoy = today ?? DateTime.UtcNow.Date;
            var h = info.Historial.OrderByDescending(x => x.Ex).ToList();
            info.Historial = h;
            info.Anunciado = h.LastOrDefault(x => x.Ex >= hoy);
            var pasados = h.Where(x => x.Ex < hoy).ToList();
            var ult12 = pasados.Where(x => x.Ex >= hoy.AddDays(-370)).ToList();
            var ult24 = pasados.Where(x => x.Ex >= hoy.AddDays(-735)).ToList();
            info.Anual = ult12.Sum(x => x.Monto);
            int n12 = ult12.Count, n24 = ult24.Count;
            info.Frecuencia = n12 >= 11 ? 12 : n12 >= 3 ? 4 : n12 == 2 ? 2 : n12 == 1 && n24 >= 2 ? 1 : 0;
            info.Irregular = info.Frecuencia == 0 && n24 > 0;
            if (info.Precio is > 0 && info.Anual > 0) info.Rendimiento = Math.Round(info.Anual / info.Precio.Value * 100, 2);

            if (info.Anunciado != null)
            {
                info.ProximaEx = info.Anunciado.Ex; info.ProximoMonto = info.Anunciado.Monto; info.Estimado = false;
            }
            else if (info.Frecuencia > 0 && pasados.Count > 0)
            {
                // El mismo intervalo que viene teniendo, con el último monto pagado
                var paso = 12 / info.Frecuencia;
                var next = pasados[0].Ex.AddMonths(paso);
                while (next < hoy) next = next.AddMonths(paso);
                info.ProximaEx = next; info.ProximoMonto = pasados[0].Monto; info.Estimado = true;
            }
        }

        /// <summary>Próximos pagos (anunciado + estimados) dentro del horizonte.</summary>
        public static List<Pago> Proyeccion(Info info, DateTime desde, DateTime hasta)
        {
            var list = new List<Pago>();
            var lag = info.Historial.Where(x => x.Pago_ != null).Select(x => (x.Pago_!.Value - x.Ex).TotalDays).DefaultIfEmpty(21).Average();
            // Ya pasó la fecha ex pero todavía no se pagó: ese cobro viene en camino
            foreach (var r in info.Historial.Where(x => x.Ex < desde && x.Ex >= desde.AddDays(-60)))
            {
                var pago = r.Pago_ ?? r.Ex.AddDays(Math.Round(lag));
                if (pago >= desde) list.Add(r with { Pago_ = pago, Anunciado = r.Pago_ != null });
            }
            if (info.Anunciado != null && info.Anunciado.Ex <= hasta) list.Add(info.Anunciado);
            if (info.Frecuencia <= 0 || info.Historial.Count == 0) return list;
            var paso = 12 / info.Frecuencia;
            var basePago = info.Anunciado ?? info.Historial.FirstOrDefault(x => x.Ex < desde);
            if (basePago == null) return list;
            var ex = basePago.Ex.AddMonths(paso);
            while (ex < desde) ex = ex.AddMonths(paso);
            for (; ex <= hasta; ex = ex.AddMonths(paso))
                list.Add(new Pago(ex, ex.AddDays(Math.Round(lag)), basePago.Monto, false));
            return list;
        }

        private async Task<Info?> YahooAsync(string sym)
        {
            try
            {
                var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(sym)}?range=5y&interval=1mo&events=div";
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(url));
                var res = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
                var meta = res.GetProperty("meta");
                var info = new Info
                {
                    Symbol = sym, Fuente = "Yahoo Finance",
                    Moneda = meta.TryGetProperty("currency", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "USD",
                    Precio = meta.TryGetProperty("regularMarketPrice", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null,
                };
                if (res.TryGetProperty("events", out var ev) && ev.TryGetProperty("dividends", out var divs))
                    foreach (var d in divs.EnumerateObject())
                    {
                        var amt = d.Value.GetProperty("amount").GetDecimal();
                        var date = DateTimeOffset.FromUnixTimeSeconds(d.Value.GetProperty("date").GetInt64()).UtcDateTime.Date;
                        if (amt > 0) info.Historial.Add(new Pago(date, null, Math.Round(amt, 6), false));
                    }
                return info;
            }
            catch (Exception ex)
            {
                _log.LogInformation("Dividendos de Yahoo para {Sym}: {Msg}", sym, ex.Message);
                return null;
            }
        }

        private async Task<List<Pago>?> NasdaqAsync(string sym)
        {
            foreach (var cls in new[] { "stocks", "etf" })
            {
                try
                {
                    using var resp = await _http.GetAsync($"https://api.nasdaq.com/api/quote/{Uri.EscapeDataString(sym)}/dividends?assetclass={cls}");
                    if (!resp.IsSuccessStatusCode) continue;
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) continue;
                    if (!data.TryGetProperty("dividends", out var dv) || !dv.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
                    var list = new List<Pago>();
                    foreach (var row in rows.EnumerateArray().Take(12))
                    {
                        var ex = Date(row, "exOrEffDate"); var amt = Money(row, "amount");
                        if (ex == null || amt is not > 0) continue;
                        if (row.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String && !string.Equals(ty.GetString(), "Cash", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add(new Pago(ex.Value, Date(row, "paymentDate"), amt.Value, true));
                    }
                    if (list.Count > 0) return list;
                }
                catch (Exception ex) { _log.LogInformation("Dividendos de Nasdaq para {Sym}: {Msg}", sym, ex.Message); }
            }
            return null;
        }

        private static DateTime? Date(JsonElement e, string p) =>
            e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String &&
            DateTime.TryParseExact(v.GetString(), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        private static decimal? Money(JsonElement e, string p) =>
            e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String &&
            decimal.TryParse(v.GetString()!.Replace("$", "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
