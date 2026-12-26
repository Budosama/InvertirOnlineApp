using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// LECAPs y BONCAPs del día (precio y tasas) desde argentinadatos.com, guardadas 15 minutos.
    /// Solo letras/bonos capitalizables a tasa fija (S/T + día + mes + año), que pagan todo al vencimiento.
    /// </summary>
    public class LetrasService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<LetrasService> _log;
        private static readonly Regex Capitalizable = new(@"^[ST]\d{2}[EFMAYJLGSOND]\d$", RegexOptions.Compiled);

        public LetrasService(HttpClient http, DataCache cache, ILogger<LetrasService> log)
        {
            _http = http; _cache = cache; _log = log;
        }

        public class Letra
        {
            public string Ticker { get; set; } = "";
            public decimal Precio { get; set; }
            public decimal Tna { get; set; }
            public decimal Tea { get; set; }
            public decimal Tem { get; set; }
            public DateTime Vencimiento { get; set; }
            public int Dias { get; set; }
            public decimal? Variacion { get; set; }
            public string Tipo => Ticker.StartsWith("S") ? "LECAP" : "BONCAP";
        }

        public class Snapshot
        {
            public List<Letra> Letras { get; set; } = new();
            public DateTime? ActualizadoUtc { get; set; }
            public bool Stale { get; set; }
        }

        public async Task<Snapshot> GetAsync()
        {
            var r = await _cache.GetOrCreateAsync("letras_tasa_fija", TimeSpan.FromMinutes(15), FetchAsync);
            var s = r.Value ?? new Snapshot();
            s.Stale = r.Stale;
            return s;
        }

        private async Task<Snapshot?> FetchAsync()
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync("https://api.argentinadatos.com/v1/finanzas/letras"));
                var root = doc.RootElement;
                var arr = root.ValueKind == JsonValueKind.Array ? root : root.TryGetProperty("letras", out var l) ? l : default;
                if (arr.ValueKind != JsonValueKind.Array) return null;
                var snap = new Snapshot
                {
                    ActualizadoUtc = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("fechaActualizacion", out var f) && f.ValueKind == JsonValueKind.String
                        && DateTime.TryParse(f.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var fu) ? fu : DateTime.UtcNow,
                };
                foreach (var e in arr.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var ticker = (Str(e, "ticker") ?? "").Trim().ToUpperInvariant();
                    if (!Capitalizable.IsMatch(ticker)) continue; // deja afuera bonos con cupón (por ejemplo TY30P)
                    var precio = Num(e, "precioArs"); var tea = Num(e, "teaPorcentaje"); var tem = Num(e, "temPorcentaje");
                    if (precio is not > 0 || tea is null || tem is null) continue;
                    if (!DateTime.TryParse(Str(e, "fechaVencimiento"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var vto)) continue;
                    var dias = (int?)Num(e, "diasAlVencimiento") ?? (vto.Date - Clock.ArgentinaNow.Date).Days;
                    if (dias <= 0) continue;
                    snap.Letras.Add(new Letra
                    {
                        Ticker = ticker, Precio = precio.Value, Tea = tea.Value, Tem = tem.Value,
                        Tna = Num(e, "tnaPorcentaje") ?? 0, Vencimiento = vto, Dias = dias, Variacion = Num(e, "variacionPorcentaje"),
                    });
                }
                snap.Letras = snap.Letras.OrderBy(x => x.Dias).ToList();
                return snap.Letras.Count > 0 ? snap : null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "No se pudieron traer las LECAPs de argentinadatos.com");
                return null;
            }
        }

        private static string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        private static decimal? Num(JsonElement e, string n)
        {
            if (!e.TryGetProperty(n, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
            if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }
    }
}
