using System.Globalization;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Compara las LECAPs/BONCAPs entre sí (curva de tasas), contra el plazo fijo y contra la inflación esperada,
    /// y elige la que más paga para cada plazo.
    /// </summary>
    public static class LetrasAnalyzer
    {
        private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

        public class Row
        {
            public LetrasService.Letra L { get; init; } = null!;
            /// <summary>Ganancia total si la tenés hasta el vencimiento (%).</summary>
            public decimal AlVencimiento { get; init; }
            /// <summary>Lo que cobrás al vencimiento por cada $100 invertidos hoy.</summary>
            public decimal Cobras100 => 100 + AlVencimiento;
            /// <summary>TEA de la letra menos TEA del plazo fijo renovado (puntos porcentuales).</summary>
            public decimal? VsPlazoFijo { get; init; }
            /// <summary>Tasa mensual real con la inflación esperada (%).</summary>
            public decimal? TemReal { get; init; }
            /// <summary>Cuánto paga por encima (o por debajo) de lo esperable para su plazo según la curva (pp de TEA).</summary>
            public decimal Curva { get; init; }
            public string Plazo { get; init; } = "";
        }

        public record Bucket(string Name, int Desde, int Hasta, Row? Mejor, int Cantidad);

        public class Result
        {
            public List<Row> Rows { get; set; } = new();
            public List<Bucket> Buckets { get; set; } = new();
            public decimal? PlazoFijoTna { get; set; }
            public decimal? PlazoFijoTea { get; set; }
            public string? PlazoFijoBanco { get; set; }
            public decimal? InflacionMensual { get; set; }
            public Row? MejorParaSuPlazo { get; set; }
            /// <summary>Coeficientes de la curva TEA = a + b·ln(días), para dibujarla.</summary>
            public double CurvaA { get; set; }
            public double CurvaB { get; set; }
            public List<string> Lecturas { get; set; } = new();
        }

        public static readonly (string Name, int Desde, int Hasta)[] Plazos =
        {
            ("Hasta 1 mes", 0, 45), ("2 a 4 meses", 46, 125), ("4 a 8 meses", 126, 250), ("Más de 8 meses", 251, 100000),
        };

        public static Result Analyze(IReadOnlyList<LetrasService.Letra> letras, decimal? pfTna, string? pfBanco, decimal? inflacionMensual)
        {
            var res = new Result { PlazoFijoTna = pfTna, PlazoFijoBanco = pfBanco, InflacionMensual = inflacionMensual };
            if (pfTna is > 0) res.PlazoFijoTea = (decimal)(Math.Pow(1 + (double)pfTna.Value / 100 * 30 / 365, 365.0 / 30) - 1) * 100;
            if (letras.Count == 0) return res;

            // Curva: TEA contra el logaritmo del plazo, por mínimos cuadrados
            var xs = letras.Select(l => Math.Log(l.Dias)).ToArray();
            var ys = letras.Select(l => (double)l.Tea).ToArray();
            double mx = xs.Average(), my = ys.Average();
            double sxx = xs.Sum(x => (x - mx) * (x - mx));
            double b = sxx > 0 ? xs.Zip(ys, (x, y) => (x - mx) * (y - my)).Sum() / sxx : 0;
            double a = my - b * mx;
            res.CurvaA = a; res.CurvaB = b;

            res.Rows = letras.Select(l => new Row
            {
                L = l,
                AlVencimiento = (decimal)(Math.Pow(1 + (double)l.Tea / 100, l.Dias / 365.0) - 1) * 100,
                VsPlazoFijo = res.PlazoFijoTea is decimal pf ? l.Tea - pf : null,
                TemReal = inflacionMensual is decimal inf ? ((1 + l.Tem / 100) / (1 + inf / 100) - 1) * 100 : null,
                Curva = l.Tea - (decimal)(a + b * Math.Log(l.Dias)),
                Plazo = Plazos.First(p => l.Dias >= p.Desde && l.Dias <= p.Hasta).Name,
            }).ToList();

            foreach (var p in Plazos)
            {
                var inB = res.Rows.Where(r => r.L.Dias >= p.Desde && r.L.Dias <= p.Hasta).ToList();
                var best = inB.OrderByDescending(r => r.L.Tea).ThenByDescending(r => r.Curva).FirstOrDefault();
                res.Buckets.Add(new Bucket(p.Name, p.Desde, p.Hasta, best, inB.Count));
            }
            res.MejorParaSuPlazo = res.Rows.Count >= 4 ? res.Rows.OrderByDescending(r => r.Curva).First() : null;
            if (res.MejorParaSuPlazo is { Curva: < 0.3m }) res.MejorParaSuPlazo = null;

            // Lecturas en castellano
            var L = res.Lecturas;
            string P(decimal v) => v.ToString("0.0", Ar);
            if (res.PlazoFijoTea is decimal pft)
            {
                var mejores = res.Buckets.Where(x => x.Mejor != null).Select(x => (x.Name, D: x.Mejor!.L.Tea - pft)).ToList();
                int n = mejores.Count, pos = mejores.Count(m => m.D > 0.5m);
                if (pos == n)
                    L.Add($"En todos los plazos, la letra que más paga le gana al plazo fijo ({P(pft)} % efectivo anual): entre {P(mejores.Min(m => m.D))} y {P(mejores.Max(m => m.D))} puntos más por año.");
                else if (pos * 2 >= n && pos > 0)
                {
                    var flojos = mejores.Where(m => m.D <= 0.5m).Select(m => m.Name.ToLowerInvariant()).ToList();
                    L.Add($"En la mayoría de los plazos la letra le gana al plazo fijo ({P(pft)} % efectivo anual), hasta por {P(mejores.Max(m => m.D))} puntos por año. En {string.Join(" y ", flojos)} la diferencia es chica: ahí la ventaja de la letra es que la podés vender cualquier día.");
                }
                else if (mejores.All(m => m.D < -0.5m))
                    L.Add($"Hoy el plazo fijo ({P(pft)} % efectivo anual) paga más que las letras. La ventaja de la letra es que la podés vender antes sin perder los intereses.");
                else
                    L.Add($"Las letras pagan parecido al plazo fijo ({P(pft)} % efectivo anual). La diferencia está en la liquidez: la letra se puede vender cualquier día.");
            }
            var cortas = res.Rows.Where(r => r.L.Dias <= 60).ToList();
            var largas = res.Rows.Where(r => r.L.Dias >= 180).ToList();
            if (cortas.Count > 0 && largas.Count > 0)
            {
                var dif = largas.Average(r => r.L.Tea) - cortas.Average(r => r.L.Tea);
                if (dif > 1)
                    L.Add($"Las largas pagan {P(dif)} puntos más por año que las cortas. Si creés que las tasas van a bajar, alargar el plazo te deja fija una tasa más alta; si creés que van a subir, conviene ir corto y renovar.");
                else if (dif < -1)
                    L.Add($"La curva está invertida: las cortas pagan {P(-dif)} puntos más por año que las largas. El mercado espera que las tasas bajen; ir corto paga más hoy, pero al renovar podés encontrar tasas menores.");
                else
                    L.Add("Cortas y largas pagan casi lo mismo, así que conviene elegir el plazo según cuándo vas a necesitar la plata.");
            }
            if (inflacionMensual is decimal infm)
            {
                var ganan = res.Rows.Count(r => r.L.Tem > infm);
                L.Add(ganan == res.Rows.Count
                    ? $"Con la inflación que espera el mercado ({P(infm)} % mensual, relevamiento REM del BCRA), todas las letras dan una tasa real positiva."
                    : ganan == 0
                        ? $"Con la inflación esperada ({P(infm)} % mensual), ninguna letra le gana: en términos reales perdés poder de compra."
                        : $"Con la inflación esperada ({P(infm)} % mensual), {ganan} de {res.Rows.Count} letras le ganan. Si la inflación sube por encima de la TEM de tu letra, perdés en términos reales: la tasa queda fija.");
            }
            if (res.MejorParaSuPlazo is { } m)
                L.Add($"{m.L.Ticker} paga {P(m.Curva)} puntos más de lo esperable para su plazo según la curva: es la de mejor relación entre tasa y plazo.");
            return res;
        }
    }
}
