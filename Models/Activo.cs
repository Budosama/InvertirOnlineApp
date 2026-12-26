namespace InvertirOnlineApp.Models
{
    public class Titulo
    {
        public string simbolo { get; set; } = string.Empty;
        public string descripcion { get; set; } = string.Empty;
        public string pais { get; set; } = string.Empty;
        public string mercado { get; set; } = string.Empty;
        public string tipo { get; set; } = string.Empty;
        public string plazo { get; set; } = string.Empty;
        public string moneda { get; set; } = string.Empty;
    }

    public class Activo
    {
        public decimal cantidad { get; set; }
        public decimal comprometido { get; set; }
        public decimal puntosVariacion { get; set; }
        public decimal variacionDiaria { get; set; }
        public decimal ultimoPrecio { get; set; }
        public decimal ppc { get; set; }
        public decimal gananciaPorcentaje { get; set; }
        public decimal gananciaDinero { get; set; }
        public decimal valorizado { get; set; }
        public Titulo titulo { get; set; } = new Titulo();
        public object? parking { get; set; }
        public DateTime? fechaPrimerCompra { get; set; }
        public decimal? sumatoriaMontoCompras { get; set; }
        /// <summary>La tenencia venía valuada en dólares y se pasó a pesos con el MEP (ver PortfolioCurrency).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool ConvertidoAPesos { get; set; }
        /// <summary>Valor original en dólares, si la tenencia es en dólares.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public decimal? ValorizadoUsd { get; set; }

        /// <summary>Si se sabe desde cuándo tenés esta posición (sin fecha no se compara contra el plazo fijo).</summary>
        public bool FechaConocida => fechaPrimerCompra.HasValue;

        public int DiasDesdePrimerCompra()
        {
            if (fechaPrimerCompra.HasValue)
            {
                int rersultado = (InvertirOnlineApp.Services.Clock.ArgentinaNow.Date - fechaPrimerCompra.Value.Date).Days;
                if (rersultado >= 1)
                {
                    return rersultado;
                }
                else {
                    return 1;
                }
            }
            return 1;
        }
    }

    public class PortafolioResponse
    {
        public string pais { get; set; } = string.Empty;
        public List<Activo> activos { get; set; } = new List<Activo>();
    }

}
