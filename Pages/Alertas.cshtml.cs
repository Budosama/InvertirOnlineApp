using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Alertas de precio. Se guardan y se revisan en el navegador; acá se ofrecen las tenencias como sugerencia.</summary>
    public class AlertasModel : PageModel
    {
        private readonly IolClient _iol;
        public AlertasModel(IolClient iol) { _iol = iol; }

        public record Sugerencia(string Sym, string Nombre, string Moneda);
        public List<Sugerencia> Tenencias { get; } = new();

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "Alertas de precio";
            try
            {
                var items = await PortfolioSource.LoadAsync(HttpContext, _iol);
                foreach (var a in items ?? new())
                {
                    var s = (a.titulo?.simbolo ?? "").ToUpperInvariant();
                    var tipo = (a.titulo?.tipo ?? "").ToLowerInvariant();
                    if (s == "" || tipo.Contains("fondo") || tipo.Contains("fci")) continue;   // los FCI no cotizan en bolsa
                    if (Tenencias.Any(t => t.Sym == s)) continue;
                    Tenencias.Add(new Sugerencia(s, a.titulo?.descripcion ?? s, InvertirOnlineApp.Services.PortfolioCurrency.EsDolar(a) ? "USD" : "ARS"));
                }
            }
            catch { }
        }
    }
}
