using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// IOL informa cada tenencia en su propia moneda: un FCI en dólares (como IOL Dólar Ahorro) o un bono
    /// comprado en dólares viene valuado en US$. Para sumar la cartera hay que pasar todo a pesos con el dólar MEP.
    /// </summary>
    public static class PortfolioCurrency
    {
        public static bool EsDolar(Activo a) => (a.titulo?.moneda ?? "").Contains("dolar", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Convierte a pesos los montos de las tenencias en dólares (valorizado, ganancia, precios).
        /// Devuelve los símbolos que no se pudieron convertir porque no hay MEP.
        /// </summary>
        public static List<string> Normalize(IEnumerable<Activo>? items, decimal? mep)
        {
            var sinConvertir = new List<string>();
            if (items == null) return sinConvertir;
            foreach (var a in items)
            {
                if (!EsDolar(a) || a.ConvertidoAPesos) continue;
                if (mep is not > 0) { sinConvertir.Add(a.titulo?.simbolo ?? "?"); continue; }
                var m = mep.Value;
                a.ValorizadoUsd = a.valorizado;
                a.valorizado *= m;
                a.gananciaDinero *= m;
                a.ppc *= m;
                a.ultimoPrecio *= m;
                a.ConvertidoAPesos = true;
            }
            return sinConvertir;
        }
    }
}
