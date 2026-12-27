using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>Carga las tenencias de IOL (o las de ejemplo en modo demo) ya pasadas a pesos.</summary>
    public static class PortfolioSource
    {
        public static async Task<List<Activo>?> LoadAsync(HttpContext ctx, IolClient iol, MarketQuotesService? quotes = null)
        {
            List<Activo>? items;
            if (ctx.Session.GetString("IsDemo") == "true")
            {
                var env = ctx.RequestServices.GetRequiredService<IWebHostEnvironment>();
                var f = Path.Combine(env.ContentRootPath, "App_Data", "demo", "portafolio.json");
                items = File.Exists(f) ? JsonSerializer.Deserialize<List<Activo>>(await File.ReadAllTextAsync(f)) : new();
            }
            else
            {
                var token = await iol.GetAccessTokenAsync(ctx);
                if (string.IsNullOrEmpty(token)) return null;
                items = (await iol.GetPortfolioAsync(token))?.activos;
            }
            if (items is { Count: > 0 } && quotes != null && items.Any(PortfolioCurrency.EsDolar))
            {
                decimal? mep = null;
                try { mep = (await quotes.GetAsync()).Mep; } catch { }
                PortfolioCurrency.Normalize(items, mep);
            }
            return items;
        }

        /// <summary>
        /// Identificador anónimo de la cuenta (para separar en el navegador el historial y las alertas
        /// de cada usuario que entra desde la misma PC). No guarda el nombre de usuario.
        /// </summary>
        public static string UserKey(HttpContext ctx) => ctx.Session.GetString("UserKey") ?? (ctx.Session.GetString("IsDemo") == "true" ? "demo" : "anon");

        public static string HashUser(string username)
        {
            var h = SHA256.HashData(Encoding.UTF8.GetBytes("capitalloop:" + username.Trim().ToLowerInvariant()));
            return Convert.ToHexString(h)[..12].ToLowerInvariant();
        }
    }
}
