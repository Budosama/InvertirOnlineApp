using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Acceso a la API de IOL con manejo del token: el access_token de IOL dura ~15 minutos,
    /// así que antes de cada llamada se renueva con el refresh_token si está por vencer.
    /// (Antes, pasados 15 minutos el portafolio quedaba vacío sin ningún aviso.)
    /// </summary>
    public class IolClient
    {
        public const string SessionToken = "AuthToken";
        public const string SessionObtained = "AuthTokenObtainedUtc";
        private const string BaseUrl = "https://api.invertironline.com";

        private readonly HttpClient _http;
        private readonly ILogger<IolClient> _log;

        public enum TokenState { None, Valid, Refreshed, Expired }

        // IOL invalida el refresh_token al usarlo: si dos pedidos de la misma sesión renuevan a la vez,
        // el segundo falla. Por eso se renueva de a uno por sesión, y el token nuevo queda en memoria
        // para que los pedidos que ya estaban en curso (con la sesión vieja cargada) lo usen.
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> RefreshLocks = new();
        private static readonly ConcurrentDictionary<string, (string Json, DateTime Obtained)> Latest = new();

        /// <summary>Motivo del último error al consultar IOL (para mostrarlo en pantalla), o null.</summary>
        public string? LastError { get; private set; }

        public IolClient(HttpClient http, ILogger<IolClient> log)
        {
            _http = http;
            _log = log;
        }

        public class IolToken
        {
            [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
            [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
            [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        }

        public static void StoreToken(ISession session, string tokenJson)
        {
            var now = DateTime.UtcNow;
            session.SetString(SessionToken, tokenJson);
            session.SetString(SessionObtained, now.ToString("O"));
            Latest[session.Id] = (tokenJson, now);
        }

        public static void Forget(ISession session) => Latest.TryRemove(session.Id, out _);

        /// <summary>Devuelve un access_token vigente (renovándolo si hace falta) o null.</summary>
        public async Task<string?> GetAccessTokenAsync(HttpContext ctx) => (await GetTokenAsync(ctx)).Token;

        /// <summary>
        /// Token vigente y su estado. <see cref="TokenState.Expired"/> = venció y no se pudo renovar:
        /// hay que volver a iniciar sesión (antes la app seguía con el token vencido y todo salía vacío).
        /// </summary>
        public async Task<(string? Token, TokenState State)> GetTokenAsync(HttpContext ctx)
        {
            if (ctx.Session.GetString("IsDemo") == "true") return (null, TokenState.None);
            var (json, obtained) = Current(ctx.Session);
            var token = Parse(json);
            if (token == null) return (null, TokenState.None);
            if (!IsExpiring(token, obtained)) return (token.AccessToken, TokenState.Valid);

            var gate = RefreshLocks.GetOrAdd(ctx.Session.Id, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                // Otro pedido pudo haberlo renovado mientras esperábamos.
                (json, obtained) = Current(ctx.Session);
                token = Parse(json);
                if (token == null) return (null, TokenState.None);
                if (!IsExpiring(token, obtained))
                {
                    StoreToken(ctx.Session, json!); // deja la sesión de este pedido al día
                    return (token.AccessToken, TokenState.Refreshed);
                }
                if (!string.IsNullOrEmpty(token.RefreshToken))
                {
                    var refreshed = await RefreshAsync(token.RefreshToken);
                    var fresh = Parse(refreshed);
                    if (fresh != null)
                    {
                        StoreToken(ctx.Session, refreshed!);
                        return (fresh.AccessToken, TokenState.Refreshed);
                    }
                }
                // Venció del todo (no solo "por vencer") y no se pudo renovar.
                bool dead = DateTime.UtcNow > obtained + Lifetime(token);
                return (token.AccessToken, dead ? TokenState.Expired : TokenState.Valid);
            }
            finally { gate.Release(); }
        }

        private static (string? Json, DateTime Obtained) Current(ISession session)
        {
            var json = session.GetString(SessionToken);
            var obtained = DateTime.TryParse(session.GetString(SessionObtained), null, DateTimeStyles.RoundtripKind, out var o) ? o : DateTime.MinValue;
            if (Latest.TryGetValue(session.Id, out var mem) && mem.Obtained > obtained) return (mem.Json, mem.Obtained);
            return (json, obtained);
        }

        private static IolToken? Parse(string? json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var t = JsonSerializer.Deserialize<IolToken>(json);
                return string.IsNullOrEmpty(t?.AccessToken) ? null : t;
            }
            catch { return null; }
        }

        private static TimeSpan Lifetime(IolToken t) => TimeSpan.FromSeconds(t.ExpiresIn > 0 ? t.ExpiresIn : 900);
        private static bool IsExpiring(IolToken t, DateTime obtained) => DateTime.UtcNow > obtained + Lifetime(t) - TimeSpan.FromSeconds(60);

        private async Task<string?> RefreshAsync(string refreshToken)
        {
            try
            {
                var body = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["refresh_token"] = refreshToken,
                    ["grant_type"] = "refresh_token",
                });
                var resp = await _http.PostAsync($"{BaseUrl}/token", body);
                if (!resp.IsSuccessStatusCode)
                {
                    _log.LogWarning("IOL no renovó el token: {Status} {Body}", resp.StatusCode, await resp.Content.ReadAsStringAsync());
                    return null;
                }
                return await resp.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Error renovando el token de IOL");
                return null;
            }
        }

        private async Task<string?> GetAsync(string path, string accessToken)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            HttpResponseMessage resp;
            try { resp = await _http.SendAsync(req); }
            catch (Exception ex)
            {
                LastError = "No se pudo conectar con IOL. Probá de nuevo en unos minutos.";
                _log.LogWarning(ex, "IOL {Path} no respondió", path);
                return null;
            }
            if (!resp.IsSuccessStatusCode)
            {
                LastError = DescribeError(resp.StatusCode);
                _log.LogWarning("IOL {Path} respondió {Status}", path, resp.StatusCode);
                return null;
            }
            LastError = null;
            return await resp.Content.ReadAsStringAsync();
        }

        /// <summary>Texto para el usuario según el código de error de IOL.</summary>
        public static string DescribeError(System.Net.HttpStatusCode status) => (int)status switch
        {
            401 or 403 => "IOL rechazó la sesión (token vencido o sin permiso). Cerrá sesión y volvé a entrar.",
            429 => "IOL limitó las consultas por un rato. Esperá unos minutos y recargá.",
            >= 500 => $"IOL no está respondiendo bien (error {(int)status}). Suele ser un problema temporal de su lado.",
            _ => $"IOL respondió con un error ({(int)status}).",
        };

        public async Task<PortafolioResponse?> GetPortfolioAsync(string accessToken)
        {
            var json = await GetAsync("/api/v2/portafolio/argentina", accessToken);
            if (json == null) return null;
            try { return JsonSerializer.Deserialize<PortafolioResponse>(json); }
            catch (JsonException ex) { _log.LogWarning(ex, "Portafolio de IOL con formato inesperado"); return null; }
        }

        /// <summary>
        /// Velas diarias de BYMA desde la serie histórica de IOL (en pesos, ajustada por dividendos).
        /// Se usa para acciones que no tienen ADR en EE.UU. y no gasta cupo de Twelve Data.
        /// </summary>
        public async Task<List<Candle>?> GetDailyCandlesAsync(string simbolo, string accessToken, int days = 600)
        {
            var desde = DateTime.Today.AddDays(-days).ToString("yyyy-MM-dd");
            var hasta = DateTime.Today.ToString("yyyy-MM-dd");
            var json = await GetAsync($"/api/v2/bCBA/Titulos/{Uri.EscapeDataString(simbolo)}/Cotizacion/seriehistorica/{desde}/{hasta}/ajustada", accessToken);
            if (json == null) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
                var byDay = new SortedDictionary<DateTime, Candle>();
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (!e.TryGetProperty("fechaHora", out var f) || !DateTime.TryParse(f.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        continue;
                    decimal close = Num(e, "ultimoPrecio");
                    if (close <= 0) continue;
                    decimal open = Num(e, "apertura"), high = Num(e, "maximo"), low = Num(e, "minimo");
                    if (open <= 0) open = close;
                    if (high <= 0) high = Math.Max(open, close);
                    if (low <= 0) low = Math.Min(open, close);
                    byDay[date.Date] = new Candle(date.Date, open, high, low, close, Num(e, "volumenNominal"));
                }
                return byDay.Values.ToList();
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Serie histórica de IOL con formato inesperado para {Simbolo}", simbolo);
                return null;
            }
        }

        private static decimal Num(JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDecimal(out var d) ? d : 0;
    }
}
