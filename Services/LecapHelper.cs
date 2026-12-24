namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Las LECAP se nombran S + día + letra del mes + último dígito del año (S26F7 = 26/02/2027).
    /// Letras de mes: E F M A Y J L G S O N D.
    /// </summary>
    public static class LecapHelper
    {
        private const string Months = "EFMAYJLGSOND";

        public static DateTime? Vencimiento(string? simbolo)
        {
            if (string.IsNullOrWhiteSpace(simbolo) || simbolo.Length != 5) return null;
            if (!int.TryParse(simbolo.AsSpan(1, 2), out var dia)) return null;
            var mes = Months.IndexOf(char.ToUpperInvariant(simbolo[3])) + 1;
            if (mes == 0 || !char.IsDigit(simbolo[4])) return null;
            var digito = simbolo[4] - '0';
            // Año de la década más cercana a hoy (S30E0 = 2030, no 2020)
            var decada = DateTime.Today.Year / 10 * 10;
            var anio = decada + digito;
            if (anio < DateTime.Today.Year - 2) anio += 10;
            try { return new DateTime(anio, mes, dia); } catch { return null; }
        }

        /// <summary>Parte de la URL del graficador de IOL, p. ej. "LECAP-VTO-26-02-2027".</summary>
        public static string Slug(string? simbolo) =>
            Vencimiento(simbolo) is DateTime d ? $"LECAP-VTO-{d:dd-MM-yyyy}" : "";
    }
}
