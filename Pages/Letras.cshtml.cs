using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>LECAPs y BONCAPs: tasas del día, curva, comparación con plazo fijo e inflación, y la mejor por plazo.</summary>
    public class LetrasModel : PageModel
    {
        private readonly LetrasService _letras;
        private readonly BancoInfoService _bancos;
        private readonly EconomiaService _economia;

        public LetrasModel(LetrasService letras, BancoInfoService bancos, EconomiaService economia)
        {
            _letras = letras; _bancos = bancos; _economia = economia;
        }

        public LetrasAnalyzer.Result? Analisis { get; private set; }
        public DateTime? Actualizado { get; private set; }
        public bool Stale { get; private set; }

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "LECAPs y BONCAPs";
            var letrasTask = _letras.GetAsync();
            var bancosTask = _bancos.GetBancoInfoAsync();
            var varsTask = _economia.GetVariablesEconomicasAsync();
            await Task.WhenAll(letrasTask, bancosTask, varsTask);

            var snap = letrasTask.Result;
            Stale = snap.Stale;
            Actualizado = snap.ActualizadoUtc is DateTime u ? InvertirOnlineApp.Services.Clock.ToArgentina(u) : null;
            if (snap.Letras.Count == 0) return;

            var mejor = bancosTask.Result.FirstOrDefault(b => b.tnaClientes > 0);
            decimal? pfTna = mejor != null ? Math.Round((decimal)mejor.tnaClientes!.Value * 100, 2) : null;
            // Inflación esperada a 12 meses (REM del BCRA) pasada a mensual
            var esperada = varsTask.Result.FirstOrDefault(v => v.idVariable == 29)?.ultValorInformado;
            decimal? infM = esperada is > 0 ? (decimal)(Math.Pow(1 + (double)esperada.Value / 100, 1.0 / 12) - 1) * 100 : null;

            Analisis = LetrasAnalyzer.Analyze(snap.Letras, pfTna, mejor?.entidad, infM);
        }
    }
}
