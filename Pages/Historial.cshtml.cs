using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Evolución del portafolio con las fotos diarias que guarda el navegador.</summary>
    public class HistorialModel : PageModel
    {
        private readonly IolClient _iol;
        private readonly MarketQuotesService _mkt;
        private readonly BancoInfoService _bancos;

        public HistorialModel(IolClient iol, MarketQuotesService mkt, BancoInfoService bancos) { _iol = iol; _mkt = mkt; _bancos = bancos; }

        public string UserKey { get; private set; } = "anon";
        public decimal? Valor { get; private set; }
        public decimal? Costo { get; private set; }
        public decimal? Mep { get; private set; }
        public decimal? Tna { get; private set; }
        public bool Completa { get; private set; }

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "Historial del portafolio";
            UserKey = PortfolioSource.UserKey(HttpContext);
            var bTask = _bancos.GetBancoInfoAsync();
            try { Mep = (await _mkt.GetAsync()).Mep; } catch { }
            var items = await PortfolioSource.LoadAsync(HttpContext, _iol, _mkt);
            if (items is { Count: > 0 })
            {
                // Solo se guarda la foto si todas las tenencias quedaron en pesos
                Completa = Mep is > 0 || !items.Any(InvertirOnlineApp.Services.PortfolioCurrency.EsDolar);
                Valor = items.Sum(a => a.valorizado);
                Costo = items.Sum(a => a.valorizado - a.gananciaDinero);
            }
            try
            {
                var mejor = (await bTask).FirstOrDefault(b => b.tnaClientes > 0);
                if (mejor != null) Tna = Math.Round((decimal)mejor.tnaClientes!.Value * 100, 2);
            }
            catch { }
        }
    }
}
