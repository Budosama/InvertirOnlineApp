namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Bonos soberanos en dólares del canje 2020 (Bonares, ley argentina, y Globales, ley Nueva York).
    /// Los cronogramas salen de las condiciones de emisión del Decreto 701/2020: cupones step-up y
    /// amortizaciones semestrales el 9 de enero y el 9 de julio. Los Bonares tienen las mismas condiciones
    /// que el Global del mismo año. Cupón semestral = valor residual × tasa anual / 2 (30/360).
    /// </summary>
    public static class BondCatalog
    {
        public record RateStep(DateTime Desde, decimal Tasa);

        public record Bond(string Ticker, string Nombre, string Ley, DateTime Vencimiento,
            IReadOnlyList<RateStep> Tasas, IReadOnlyList<(DateTime Fecha, decimal Pct)> Amortizaciones)
        {
            public bool Global => Ticker.StartsWith("GD");
            public string Par => Ticker switch { "AL29" => "GD29", "AL30" => "GD30", "AL35" => "GD35", "AE38" => "GD38", "AL41" => "GD41",
                "GD29" => "AL29", "GD30" => "AL30", "GD35" => "AL35", "GD38" => "AE38", "GD41" => "AL41", _ => "" };
        }

        public record Flujo(DateTime Fecha, decimal Renta, decimal Amortizacion, decimal ResidualAntes)
        {
            public decimal Total => Renta + Amortizacion;
        }

        private static DateTime D(int y, int m, int d = 9) => new(y, m, d);
        private static List<RateStep> R(params (int Y, decimal T)[] steps) => steps.Select(s => new RateStep(D(s.Y, 7), s.T)).ToList();

        /// <summary>Cuotas iguales semestrales entre dos fechas de pago (inclusive).</summary>
        private static List<(DateTime, decimal)> Iguales(DateTime desde, DateTime hasta)
        {
            var fechas = new List<DateTime>();
            for (var f = desde; f <= hasta; f = f.AddMonths(6)) fechas.Add(f);
            var cuota = 100m / fechas.Count;
            return fechas.Select(f => (f, cuota)).ToList();
        }

        // Tasas: la que rige desde el 9/7 del año indicado (la primera, 0,125 %, desde la emisión en 2020)
        private static readonly List<RateStep> T29 = new() { new(D(2020, 9, 4), 1.00m) };
        private static readonly List<RateStep> T30 = R((2020, 0.125m), (2021, 0.50m), (2023, 0.75m), (2027, 1.75m));
        private static readonly List<RateStep> T35 = R((2020, 0.125m), (2021, 1.125m), (2022, 1.50m), (2023, 3.625m), (2024, 4.125m), (2027, 4.75m), (2028, 5.00m));
        private static readonly List<RateStep> T38 = R((2020, 0.125m), (2021, 2.00m), (2022, 3.875m), (2023, 4.25m), (2024, 5.00m));
        private static readonly List<RateStep> T41 = R((2020, 0.125m), (2021, 2.50m), (2022, 3.50m), (2029, 4.875m));
        private static readonly List<RateStep> T46 = R((2020, 0.125m), (2021, 1.125m), (2022, 1.50m), (2023, 3.625m), (2024, 4.125m), (2027, 4.375m), (2028, 5.00m));

        private static readonly List<(DateTime, decimal)> A29 = Iguales(D(2025, 1), D(2029, 7));
        private static readonly List<(DateTime, decimal)> A30 = new List<(DateTime, decimal)> { (D(2024, 7), 4m) }.Concat(Iguales(D(2025, 1), D(2030, 7)).Select(x => (x.Item1, 8m))).ToList();
        private static readonly List<(DateTime, decimal)> A35 = Iguales(D(2031, 1), D(2035, 7));
        private static readonly List<(DateTime, decimal)> A38 = Iguales(D(2027, 7), D(2038, 1));
        private static readonly List<(DateTime, decimal)> A41 = Iguales(D(2028, 1), D(2041, 7));
        private static readonly List<(DateTime, decimal)> A46 = Iguales(D(2025, 1), D(2046, 7));

        public static readonly IReadOnlyList<Bond> All = new List<Bond>
        {
            new("AL29", "Bonar 2029", "Argentina", D(2029, 7), T29, A29),
            new("AL30", "Bonar 2030", "Argentina", D(2030, 7), T30, A30),
            new("AL35", "Bonar 2035", "Argentina", D(2035, 7), T35, A35),
            new("AE38", "Bonar 2038", "Argentina", D(2038, 1), T38, A38),
            new("AL41", "Bonar 2041", "Argentina", D(2041, 7), T41, A41),
            new("GD29", "Global 2029", "Nueva York", D(2029, 7), T29, A29),
            new("GD30", "Global 2030", "Nueva York", D(2030, 7), T30, A30),
            new("GD35", "Global 2035", "Nueva York", D(2035, 7), T35, A35),
            new("GD38", "Global 2038", "Nueva York", D(2038, 1), T38, A38),
            new("GD41", "Global 2041", "Nueva York", D(2041, 7), T41, A41),
            new("GD46", "Global 2046", "Nueva York", D(2046, 7), T46, A46),
        };

        public static Bond? Find(string t) => All.FirstOrDefault(b => b.Ticker.Equals(t, StringComparison.OrdinalIgnoreCase));

        /// <summary>Tasa del período que termina en la fecha de pago (cambia el 9/7: el pago de julio usa la tasa vieja).</summary>
        private static decimal TasaPeriodo(Bond b, DateTime inicioPeriodo) => b.Tasas.Last(s => s.Desde <= inicioPeriodo).Tasa;

        /// <summary>Todos los pagos del bono, desde el primero hasta el vencimiento, por cada 100 nominales originales.</summary>
        public static List<Flujo> Flujos(Bond b)
        {
            var list = new List<Flujo>();
            decimal residual = 100;
            var inicio = new DateTime(2020, 9, 4);
            for (var f = D(2021, 7); f <= b.Vencimiento; f = f.AddMonths(6))
            {
                var tasa = TasaPeriodo(b, inicio);
                // El primer período (sep-2020 a jul-2021) no es semestral: se cuenta por días 30/360
                var fraccion = list.Count == 0 ? Days360(inicio, f) / 360m : 0.5m;
                var renta = Math.Round(residual * tasa / 100 * fraccion, 6);
                var amort = b.Amortizaciones.Where(a => a.Fecha == f).Sum(a => a.Pct);
                list.Add(new Flujo(f, renta, amort, residual));
                residual -= amort;
                inicio = f;
            }
            return list;
        }

        public static decimal Days360(DateTime a, DateTime b)
        {
            int d1 = Math.Min(a.Day, 30), d2 = b.Day == 31 && d1 == 30 ? 30 : b.Day;
            return (b.Year - a.Year) * 360 + (b.Month - a.Month) * 30 + (d2 - d1);
        }
    }

    public static class BondMath
    {
        public class Result
        {
            public required BondCatalog.Bond Bond { get; init; }
            public decimal Precio { get; init; }           // US$ por 100 nominales originales
            public DateTime Liquidacion { get; init; }
            public decimal Residual { get; init; }          // % del capital que falta devolver
            public decimal Intereses { get; init; }         // corridos, por 100 originales
            public decimal ValorTecnico { get; init; }      // residual + corridos
            public decimal Paridad { get; init; }           // precio / valor técnico
            public decimal? Tir { get; init; }              // efectiva anual, %
            public decimal? DurationMod { get; init; }      // años
            public decimal? Duration { get; init; }         // Macaulay, años
            public decimal CuponActual { get; init; }       // tasa anual vigente
            public decimal RentaCorriente { get; init; }    // renta de los próximos 12 meses / precio
            public BondCatalog.Flujo? Proximo { get; init; }
            public List<BondCatalog.Flujo> Restantes { get; init; } = new();
            public decimal VidaPromedio { get; init; }
        }

        /// <summary>Calcula TIR, duration y paridad para un precio en dólares por 100 nominales originales.</summary>
        public static Result Analyze(BondCatalog.Bond b, decimal precio, DateTime liquidacion)
        {
            var flujos = BondCatalog.Flujos(b);
            var rest = flujos.Where(f => f.Fecha > liquidacion).ToList();
            var prev = flujos.LastOrDefault(f => f.Fecha <= liquidacion);
            var inicio = prev?.Fecha ?? new DateTime(2020, 9, 4);
            var residual = rest.Count > 0 ? rest[0].ResidualAntes : 0;
            var tasa = b.Tasas.Last(s => s.Desde <= inicio).Tasa;
            var corridos = residual * tasa / 100 * BondCatalog.Days360(inicio, liquidacion) / 360m;
            var vt = residual + corridos;

            decimal? tir = null, dur = null, mdur = null;
            if (precio > 0 && rest.Count > 0)
            {
                var t = rest.Select(f => (f.Fecha - liquidacion).Days / 365.0).ToArray();
                var cf = rest.Select(f => (double)f.Total).ToArray();
                double Pv(double y) { double s = 0; for (int i = 0; i < t.Length; i++) s += cf[i] / Math.Pow(1 + y, t[i]); return s; }
                // Bisección: robusta para cualquier precio razonable
                double lo = -0.5, hi = 3.0, p = (double)precio;
                if (Pv(lo) > p && Pv(hi) < p)
                {
                    for (int k = 0; k < 200; k++) { var mid = (lo + hi) / 2; if (Pv(mid) > p) lo = mid; else hi = mid; }
                    var y = (lo + hi) / 2;
                    tir = (decimal)Math.Round(y * 100, 2);
                    double mac = 0; for (int i = 0; i < t.Length; i++) mac += t[i] * cf[i] / Math.Pow(1 + y, t[i]);
                    mac /= Pv(y);
                    dur = (decimal)Math.Round(mac, 2);
                    mdur = (decimal)Math.Round(mac / (1 + y), 2);
                }
            }
            var renta12 = rest.Where(f => f.Fecha <= liquidacion.AddYears(1)).Sum(f => f.Renta);
            var amortTot = rest.Sum(f => f.Amortizacion);
            var vida = amortTot > 0 ? rest.Sum(f => f.Amortizacion * (decimal)((f.Fecha - liquidacion).Days / 365.0)) / amortTot : 0;
            return new Result
            {
                Bond = b, Precio = precio, Liquidacion = liquidacion, Residual = residual, Intereses = Math.Round(corridos, 4),
                ValorTecnico = Math.Round(vt, 4), Paridad = vt > 0 ? Math.Round(precio / vt * 100, 2) : 0, Tir = tir, Duration = dur, DurationMod = mdur,
                CuponActual = b.Tasas.Last(s => s.Desde <= liquidacion).Tasa, RentaCorriente = precio > 0 ? Math.Round(renta12 / precio * 100, 2) : 0,
                Proximo = rest.FirstOrDefault(), Restantes = rest, VidaPromedio = Math.Round(vida, 2),
            };
        }

        /// <summary>Liquidación T+1 hábil (sin contemplar feriados).</summary>
        public static DateTime Settlement(DateTime hoy)
        {
            var d = hoy.Date.AddDays(1);
            while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
            return d;
        }
    }
}
