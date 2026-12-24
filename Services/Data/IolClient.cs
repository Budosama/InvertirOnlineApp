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
            session.SetString(SessionToken, tokenJson);
            session.SetString(SessionObtained, DateTime.UtcNow.ToString("O"));
        }

        /// <summary>Devuelve un access_token vigente (renovándolo si hace falta) o null.</summary>
        public async Task<string?> GetAccessTokenAsync(HttpContext ctx)
        {
            if (ctx.Session.GetString("IsDemo") == "true") return null;
            var json = ctx.Session.GetString(SessionToken);
            if (string.IsNullOrEmpty(json)) return null;

            IolToken? token;
            try { token = JsonSerializer.Deserialize<IolToken>(json); }
            catch { return null; }
            if (string.IsNullOrEmpty(token?.AccessToken)) return null;

            var obtainedRaw = ctx.Session.GetString(SessionObtained);
            var obtained = DateTime.TryParse(obtainedRaw, null, DateTimeStyles.RoundtripKind, out var o) ? o : DateTime.MinValue;
            var lifetime = TimeSpan.FromSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 900);
            bool expiring = DateTime.UtcNow > obtained + lifetime - TimeSpan.FromSeconds(60);

            if (expiring && !string.IsNullOrEmpty(token.RefreshToken))
            {
                var refreshed = await RefreshAsync(token.RefreshToken);
                if (refreshed != null)
                {
                    StoreToken(ctx.Session, refreshed);
                    return JsonSerializer.Deserialize<IolToken>(refreshed)?.AccessToken;
                }
            }
            return token.AccessToken;
        }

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
                    _log.LogWarning("IOL no renovó el token: {Status}", resp.StatusCode);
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
            var resp = await _http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                _log.LogWarning("IOL {Path} respondió {Status}", path, resp.StatusCode);
                return null;
            }
            return await resp.Content.ReadAsStringAsync();
        }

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
