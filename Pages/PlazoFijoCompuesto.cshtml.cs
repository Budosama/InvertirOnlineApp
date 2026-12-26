using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>
    /// Calculadora de plazo fijo renovado cada 30 días con los intereses, con aporte mensual opcional
    /// y, si se indica la inflación, el resultado en pesos de hoy.
    /// </summary>
    public class PlazoFijoCompuestoModel : PageModel
    {
        private readonly BancoInfoService _bancos;
        private readonly EconomiaService _economia;

        public PlazoFijoCompuestoModel(BancoInfoService bancos, EconomiaService economia)
        {
            _bancos = bancos;
            _economia = economia;
        }

        [BindProperty] public decimal CapitalInicial { get; set; } = 1_000_000;
        [BindProperty] public decimal Tna { get; set; }
        [BindProperty] public int PlazoMeses { get; set; } = 12;
        [BindProperty] public decimal AgregadoMensual { get; set; }
        /// <summary>Inflación mensual esperada (%), opcional: para ver el resultado en pesos de hoy.</summary>
        [BindProperty] public decimal? InflacionMensual { get; set; }

        public string? MejorBanco { get; private set; }
        public string? Error { get; private set; }
        public decimal? Resultado { get; set; }
        public decimal TotalAportado { get; private set; }
        public decimal Intereses { get; private set; }
        public decimal? ResultadoReal { get; private set; }

        public List<DetalleMes> DetalleMesAMes { get; set; } = new List<DetalleMes>();

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "Plazo fijo compuesto";
            // Propone la mejor tasa del día y la inflación esperada del BCRA (REM), si llegan
            var bancos = await _bancos.GetBancoInfoAsync();
            var mejor = bancos.FirstOrDefault(b => b.tnaClientes > 0);
            if (mejor != null) { Tna = Math.Round((decimal)mejor.tnaClientes!.Value * 100, 2); MejorBanco = mejor.entidad; }
            var vars = await _economia.GetVariablesEconomicasAsync();
            var esperada12m = vars.FirstOrDefault(v => v.idVariable == 29)?.ultValorInformado;
            if (esperada12m is > 0)
                InflacionMensual = Math.Round((decimal)(Math.Pow(1 + (double)esperada12m.Value / 100, 1.0 / 12) - 1) * 100, 2);
        }

        public IActionResult OnPost()
        {
            ViewData["Title"] = "Plazo fijo compuesto";
            if (CapitalInicial < 0 || AgregadoMensual < 0) Error = "El capital y el aporte no pueden ser negativos.";
            else if (Tna <= 0 || Tna > 1000) Error = "Escribí una TNA mayor a 0 (por ejemplo 29,5).";
            else if (PlazoMeses < 1 || PlazoMeses > 600) Error = "El plazo tiene que estar entre 1 y 600 meses.";
            if (Error != null) return Page();

            // Cada renovación de 30 días paga TNA × 30/365 (así calculan los bancos)
            decimal tasaPeriodo = Tna / 100 * 30 / 365;
            decimal monto = CapitalInicial;
            decimal inflacion = (InflacionMensual ?? 0) / 100;
            decimal deflactor = 1;

            for (int i = 0; i < PlazoMeses; i++)
            {
                decimal capitalInicialMes = monto;
                decimal interes = monto * tasaPeriodo;
                monto += interes + AgregadoMensual;
                Intereses += interes;
                deflactor *= 1 + inflacion;
                DetalleMesAMes.Add(new DetalleMes
                {
                    Mes = i + 1,
                    CapitalInicial = capitalInicialMes,
                    InteresGanado = interes,
                    AgregadoMensual = AgregadoMensual,
                    TotalAcumulado = monto,
                    TotalReal = InflacionMensual is > 0 ? monto / deflactor : null,
                });
            }

            Resultado = monto;
            TotalAportado = CapitalInicial + AgregadoMensual * PlazoMeses;
            if (InflacionMensual is > 0) ResultadoReal = monto / deflactor;
            return Page();
        }
    }

    public class DetalleMes
    {
        public int Mes { get; set; }
        public decimal CapitalInicial { get; set; }
        public decimal InteresGanado { get; set; }
        public decimal AgregadoMensual { get; set; }
        public decimal TotalAcumulado { get; set; }
        public decimal? TotalReal { get; set; }
    }
}
