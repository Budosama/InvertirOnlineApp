using System.Globalization;
using System.Text.RegularExpressions;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Data;
using InvertirOnlineApp.Services;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Diagnóstico del portafolio con reglas explícitas (concentración, sectores, moneda, riesgo Argentina,
    /// rendimiento contra el plazo fijo...). Cada hallazgo dice qué pasa, por qué importa y qué se puede hacer.
    /// </summary>
    public static class PortfolioAdvisor
    {
        private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

        public record Slice(string Name, decimal Pct, string Key);

        public class Finding
        {
            public string Tone { get; set; } = "info"; // good | info | warn | bad
            public string Title { get; set; } = "";
            public string Detail { get; set; } = "";
            public string? Action { get; set; }
            public string? Link { get; set; }
            public string? LinkText { get; set; }
            public int Order => Tone switch { "bad" => 0, "warn" => 1, "info" => 2, _ => 3 };
        }

        public class Diagnosis
        {
            public int Score { get; set; }
            public string ScoreLabel { get; set; } = "";
            public decimal Total { get; set; }
            public int Count { get; set; }
            public List<Slice> ByExposure { get; set; } = new();
            public List<Slice> ByType { get; set; } = new();
            public List<Slice> BySector { get; set; } = new();
            public List<Finding> Findings { get; set; } = new();
            /// <summary>Sectores del ranking que no tenés o pesan menos de 3 % (para sugerir el próximo aporte).</summary>
            public List<string> MissingSectors { get; set; } = new();
            /// <summary>Posiciones a no seguir sumando (ya pesan mucho).</summary>
            public List<string> Overweight { get; set; } = new();
            /// <summary>Perfil usado (null si el usuario no hizo el test).</summary>
            public InvestorProfile? Perfil { get; set; }
            public decimal RentaVariable { get; set; }
            public decimal RentaFija { get; set; }
            public decimal Cripto { get; set; }
            /// <summary>Según el perfil, el próximo aporte conviene a renta fija (true), a renta variable (false) o da igual (null).</summary>
            public bool? AporteARentaFija { get; set; }
        }

        private class Pos
        {
            public string Sym = "", Type = "", Exposure = "", Sector = "";
            public bool Argentina;
            public decimal Value, W, G;
            public int Days;
            public decimal Pf;
        }

        private static string P(decimal v) => v.ToString(v < 10 && v != Math.Round(v) ? "0.#" : "0", Ar) + " %";
        private static string M(decimal v) => "$ " + Math.Round(v, 0).ToString("#,##0", Ar);
        private static string List(IEnumerable<string> xs)
        {
            var l = xs.ToList();
            return l.Count <= 1 ? string.Join("", l) : string.Join(", ", l.Take(l.Count - 1)) + " y " + l[^1];
        }

        /// <param name="pfForDays">Rendimiento de un plazo fijo en N días (%), o 0 si no hay TNA.</param>
        /// <param name="mep">Dólar MEP, para valuar en pesos las tenencias nominadas en dólares.</param>
        public static Diagnosis Analyze(IReadOnlyList<Activo> items, Func<int, decimal> pfForDays, decimal? mep, InvestorProfile? perfil = null)
        {
            var d = new Diagnosis { Perfil = perfil };
            var t = perfil?.Objetivos;
            int maxPos = t?.MaxPosicion ?? 15;     // a partir de acá, una sola acción pesa demasiado
            int criptoMax = t?.CriptoMax ?? 10;
            var pos = items.Where(i => i.titulo != null).Select(i =>
            {
                var sym = i.titulo.simbolo.ToUpperInvariant();
                var type = TypeOf(i.titulo.tipo, sym);
                var sector = type is "CEDEARs" or "Acciones argentinas" ? ScreenerUniverse.BroadSector(sym, i.titulo.tipo) : "";
                var usd = (i.titulo.moneda ?? "").Contains("dolar", StringComparison.OrdinalIgnoreCase);
                var exposure = ExposureOf(type, sym, sector, usd);
                return new Pos
                {
                    Sym = sym, Type = type, Sector = sector, Exposure = exposure,
                    Argentina = type != "CEDEARs" && type != "Fondos (FCI)",
                    // Si la página ya la pasó a pesos (PortfolioCurrency) no se vuelve a convertir
                    Value = usd && !i.ConvertidoAPesos && mep is > 0 ? i.valorizado * mep.Value : i.valorizado,
                    G = i.gananciaPorcentaje, Days = i.DiasDesdePrimerCompra(), Pf = pfForDays(i.DiasDesdePrimerCompra()),
                };
            }).Where(p => p.Value > 0).ToList();

            d.Total = pos.Sum(p => p.Value);
            d.Count = pos.Count;
            if (d.Total <= 0 || pos.Count == 0) return d;
            foreach (var p in pos) p.W = p.Value / d.Total * 100;
            pos = pos.OrderByDescending(p => p.W).ToList();

            d.ByType = Slices(pos, p => p.Type);
            d.ByExposure = Slices(pos, p => p.Exposure);
            d.BySector = Slices(pos.Where(p => p.Sector != ""), p => p.Sector);

            decimal Pct(Func<Pos, bool> f) => pos.Where(f).Sum(p => p.W);
            var f = d.Findings;

            // 1) La posición más grande (sin contar ETFs de índice amplio, que ya están diversificados,
            // ni los FCI (un fondo de ahorro en dólares o money market no "cae 30 %" como una acción)
            var single = pos.Where(p => !IndexEtfs.Contains(p.Sym) && p.Type != "Fondos (FCI)").ToList();
            var top = single.Count > 0 ? single[0] : pos[0];
            if (pos.Count > 1 && top.W > maxPos + 10)
            {
                var sell = top.Value - maxPos / 100m * d.Total;
                f.Add(new Finding
                {
                    Tone = "bad", Title = $"{top.Sym} pesa {P(top.W)} de la cartera",
                    Detail = $"Si {top.Sym} cae 30 %, tu cartera pierde {P(top.W * 0.3m)} solo por esa posición.",
                    Action = $"Para llevarla a {maxPos} %{(t != null ? $" (lo recomendado para un perfil {t.Perfil.ToLowerInvariant()})" : "")}: no le sumes en los próximos aportes, o vendé cerca de {M(sell)} y repartilo en el resto.",
                });
                d.Overweight.Add(top.Sym);
            }
            else if (pos.Count > 1 && top.W > maxPos)
            {
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"{top.Sym} pesa {P(top.W)} de la cartera",
                    Detail = $"Arriba de {maxPos} %{(t != null ? $" (el límite para tu perfil {t.Perfil.ToLowerInvariant()})" : "")}, una sola posición ya mueve mucho el resultado total.",
                    Action = $"Con los próximos aportes, priorizá otras posiciones antes que {top.Sym}.",
                });
                d.Overweight.Add(top.Sym);
            }
            else if (pos.Count > 1)
                f.Add(new Finding { Tone = "good", Title = $"Ninguna acción pasa el {maxPos} %", Detail = $"La más grande es {top.Sym}, con {P(top.W)}." });
            d.Overweight.AddRange(single.Where(p => p != top && p.W > maxPos).Select(p => p.Sym));

            // 2) Diversificación real (número efectivo de posiciones)
            var hhi = pos.Sum(p => (p.W / 100) * (p.W / 100));
            var eff = hhi > 0 ? 1 / hhi : 0;
            if (pos.Count < 5)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"Tenés solo {pos.Count} {(pos.Count == 1 ? "posición" : "posiciones")}",
                    Detail = "Con tan pocas, un mal resultado en una empresa pesa mucho.",
                    Action = "Sumá de a poco entre 8 y 15 posiciones de distintos sectores, o un ETF amplio como SPY.",
                });
            else if (eff < 4)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"Se comporta como si tuvieras {eff.ToString("0.#", Ar)} posiciones",
                    Detail = $"Tenés {pos.Count}, pero el peso está en pocas: las 3 más grandes suman {P(pos.Take(3).Sum(p => p.W))}.",
                    Action = "Repartí los próximos aportes en las que hoy pesan poco.",
                });
            else if (eff >= 8)
                f.Add(new Finding { Tone = "good", Title = "Buena diversificación", Detail = $"Equivale a {eff.ToString("0", Ar)} posiciones del mismo peso." });

            // 3) Posiciones chicas que no mueven la aguja
            var tiny = pos.Where(p => p.W < 1.5m).ToList();
            if (tiny.Count >= 3)
                f.Add(new Finding
                {
                    Tone = "info", Title = $"{tiny.Count} posiciones pesan menos de 1,5 % cada una",
                    Detail = $"{List(tiny.Select(t => t.Sym))}: entre todas suman {P(tiny.Sum(t => t.W))}. Hoy casi no cambian el resultado.",
                    Action = "Si no pensás sumarles, consolidalas en las que más confianza te dan.",
                });

            // 4) Sectores
            var sectors = d.BySector.Where(s => ScreenerUniverse.Sectors.Contains(s.Name)).ToList();
            var topSector = sectors.FirstOrDefault();
            d.MissingSectors = ScreenerUniverse.Sectors.Where(s => sectors.FirstOrDefault(x => x.Name == s) is not { } x || x.Pct < 3).ToList();
            var sectorShareOfTotal = topSector != null ? Pct(p => p.Sector == topSector.Name) : 0;
            if (topSector != null && sectorShareOfTotal > 40)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"{topSector.Name} es {P(sectorShareOfTotal)} de la cartera",
                    Detail = "Las empresas de un mismo sector suelen caer juntas cuando el sector corrige.",
                    Action = d.MissingSectors.Count > 0
                        ? $"Sumá sectores que no tenés o pesan poco: {List(d.MissingSectors.Select(s => s.ToLowerInvariant()))}."
                        : "Con los próximos aportes, priorizá otros sectores.",
                    Link = "/Ranking", LinkText = "Ver las mejores empresas por sector",
                });
            else if (sectors.Count(s => s.Pct >= 5) >= 4)
                f.Add(new Finding { Tone = "good", Title = $"Repartida en {sectors.Count(s => s.Pct >= 5)} sectores", Detail = "Ningún sector domina la cartera." });

            // 5) Moneda
            var dollar = Pct(p => p.Exposure.StartsWith("Dólar") || p.Exposure == "Cripto");
            var pesosLiquid = Pct(p => p.Exposure == "Pesos tasa fija" || p.Type == "Fondos (FCI)");
            if (dollar < 30)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"Solo {P(dollar)} está en activos dolarizados",
                    Detail = "El resto depende del peso: una devaluación le pega de lleno a la mayor parte de la cartera.",
                    Action = "Para un horizonte largo, subí la parte en CEDEARs o bonos en dólares con los próximos aportes.",
                });
            else if (dollar > 95 && pesosLiquid < 3)
                f.Add(new Finding
                {
                    Tone = "info", Title = "Casi todo está dolarizado",
                    Detail = "Está bien para el largo plazo. Si vas a necesitar pesos pronto, no conviene tener que vender CEDEARs en una baja.",
                    Action = "Para plata que vas a usar en meses, usá instrumentos cortos en pesos (LECAPs, cauciones o un FCI money market).",
                });
            else
                f.Add(new Finding
                {
                    Tone = "good", Title = dollar >= 60 ? "Bien cubierta contra una devaluación" : "Equilibrio entre dólares y pesos",
                    Detail = $"{P(dollar)} en activos dolarizados y {P(100 - dollar)} en pesos.",
                });

            // 6) Riesgo Argentina
            var arg = Pct(p => p.Argentina);
            if (arg > 60)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"{P(arg)} depende de Argentina",
                    Detail = "Acciones, bonos y letras locales tienden a moverse juntos cuando sube el riesgo país.",
                    Action = "Sumá exposición al exterior con CEDEARs para repartir ese riesgo.",
                });

            // 7) Contra el plazo fijo (solo tenencias con más de 90 días: antes es ruido)
            var aged = pos.Where(p => p.Days >= 90 && p.Pf > 0).ToList();
            var under = aged.Where(p => p.G < p.Pf).ToList();
            if (under.Count > 0)
            {
                var w = under.Sum(p => p.W);
                f.Add(new Finding
                {
                    Tone = w > 40 ? "warn" : "info",
                    Title = $"{under.Count} {(under.Count == 1 ? "tenencia rinde" : "tenencias rinden")} menos que un plazo fijo",
                    Detail = $"{List(under.Take(6).Select(p => p.Sym))}{(under.Count > 6 ? " y otras" : "")}: {P(w)} de la cartera, comparando desde la fecha de compra.",
                    Action = "No hace falta venderlas, pero revisá si el motivo por el que las compraste sigue en pie.",
                    Link = "/FundamentalAnalysis", LinkText = "Revisar en el análisis fundamental",
                });
            }
            else if (aged.Count >= 3)
                f.Add(new Finding { Tone = "good", Title = "Todas le ganan al plazo fijo", Detail = "Las tenencias con más de 90 días rinden más que un plazo fijo de los mismos días." });

            // 8) Pérdidas grandes
            var losers = pos.Where(p => p.G <= -20).ToList();
            if (losers.Count > 0)
            {
                var w = losers.Sum(p => p.W);
                f.Add(new Finding
                {
                    Tone = w > 10 ? "bad" : "warn",
                    Title = losers.Count == 1 ? $"{losers[0].Sym} pierde {P(-losers[0].G)}" : $"{losers.Count} tenencias pierden más de 20 %",
                    Detail = losers.Count == 1 ? $"Pesa {P(losers[0].W)} de la cartera." : $"{List(losers.Select(p => $"{p.Sym} ({p.G.ToString("0", Ar)} %)"))}: {P(w)} de la cartera.",
                    Action = "Antes de promediar a la baja, mirá si el negocio empeoró. Si es así, vender y rotar suele ser mejor que esperar.",
                    Link = "/TecnicalAnalysis", LinkText = "Ver tendencia y stop sugerido",
                });
            }

            // 9) Ganadoras que crecieron demasiado
            foreach (var p in pos.Where(p => p.G >= 50 && p.W >= 12))
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"{p.Sym} ganó {P(p.G)} y ya pesa {P(p.W)}",
                    Detail = "Las ganadoras se agrandan solas y concentran la cartera sin que lo decidas.",
                    Action = "Tomar una parte de la ganancia y rebalancear baja el riesgo sin salir del todo.",
                });

            // 10) ETFs que ya contienen las acciones que tenés
            var etfs = pos.Where(p => IndexEtfs.Contains(p.Sym)).Select(p => p.Sym).ToList();
            var dup = pos.Where(p => MegaCaps.Contains(p.Sym)).Select(p => p.Sym).ToList();
            if (etfs.Count > 0 && dup.Count > 0)
                f.Add(new Finding
                {
                    Tone = "info", Title = $"{List(etfs)} ya incluye{(etfs.Count > 1 ? "n" : "")} {List(dup.Take(4))}",
                    Detail = "Tu exposición real a esas empresas es mayor de lo que muestra la tabla.",
                });

            // 11) Cripto
            var crypto = Pct(p => p.Exposure == "Cripto");
            if (crypto > criptoMax)
                f.Add(new Finding
                {
                    Tone = "warn", Title = $"Cripto es {P(crypto)} de la cartera",
                    Detail = "Puede caer 50 % o más en pocos meses.",
                    Action = t != null ? $"Para un perfil {t.Perfil.ToLowerInvariant()}, que no pase del {criptoMax} % del total." : "Si querés mantener la exposición, que no pase de 5 a 10 % del total.",
                });

            // 12) Sin renta fija
            // (con perfil, lo cubre la comparación contra la cartera recomendada)
            if (t == null && Pct(p => p.Type is "Bonos" or "Letras" or "Obligaciones negociables" or "Cauciones") == 0 && pos.Count >= 3)
                f.Add(new Finding
                {
                    Tone = "info", Title = "No tenés renta fija",
                    Detail = "Toda la cartera es renta variable: con horizonte largo está bien, pero vas a ver caídas fuertes sin nada que las amortigüe.",
                });

            // 13) Frente al perfil del usuario
            d.Cripto = crypto;
            d.RentaVariable = Pct(p => (p.Type is "CEDEARs" or "Acciones argentinas") && p.Exposure != "Cripto");
            d.RentaFija = Math.Max(0, 100 - d.RentaVariable - d.Cripto);
            if (t != null)
            {
                var rv = d.RentaVariable;
                var perfilTxt = t.Perfil.ToLowerInvariant();
                if (rv > t.RvMax + 3)
                {
                    d.AporteARentaFija = true;
                    f.Add(new Finding
                    {
                        Tone = rv > t.RvMax + 15 ? "bad" : "warn",
                        Title = $"Tenés {P(rv)} en renta variable; para tu perfil {perfilTxt} se recomienda {t.RvMin}–{t.RvMax} %",
                        Detail = $"Si las acciones caen 30 %, tu cartera caería cerca de {P(rv * 0.3m)}. Es más riesgo del que encaja con tus respuestas.",
                        Action = $"Para acercarte a {t.RvObjetivo} %, pasá cerca de {M((rv - t.RvObjetivo) / 100 * d.Total)} a renta fija (LECAPs, FCI, bonos cortos) o llevá ahí los próximos aportes.",
                        Link = "/Letras", LinkText = "Ver qué LECAP paga más",
                    });
                }
                else if (rv < t.RvMin - 3)
                {
                    d.AporteARentaFija = false;
                    f.Add(new Finding
                    {
                        Tone = rv < t.RvMin - 15 ? "warn" : "info",
                        Title = $"Tenés {P(rv)} en renta variable; tu perfil {perfilTxt} admite {t.RvMin}–{t.RvMax} %",
                        Detail = perfil!.Objetivo == "crecimiento"
                            ? "Para tu objetivo de hacer crecer el capital, estás más conservador de lo necesario."
                            : "Estás por debajo de lo que tu perfil tolera: podrías buscar algo más de rendimiento.",
                        Action = $"Para acercarte a {t.RvObjetivo} %, podrías llevar cerca de {M((t.RvObjetivo - rv) / 100 * d.Total)} a CEDEARs diversificados (por ejemplo un ETF amplio como SPY) o a las mejores empresas del ranking.",
                        Link = "/Ranking", LinkText = "Ver el ranking por sector",
                    });
                }
                else
                    f.Add(new Finding { Tone = "good", Title = $"Coincide con tu perfil {perfilTxt}", Detail = $"{P(rv)} en renta variable, dentro de lo recomendado ({t.RvMin}–{t.RvMax} %)." });

                if (perfil!.Horizonte == "corto" && d.RentaFija < 50)
                    f.Add(new Finding
                    {
                        Tone = "warn", Title = "Vas a necesitar la plata pronto y la mayor parte está en activos que suben y bajan",
                        Detail = $"Solo {P(d.RentaFija)} está en renta fija o liquidez. Si hay una baja justo cuando la necesitás, tendrías que vender perdiendo.",
                        Action = "Lo que vas a usar en menos de un año conviene tenerlo en LECAPs que venzan antes de esa fecha, cauciones o un FCI money market.",
                        Link = "/Fondos", LinkText = "Ver FCI y cauciones",
                    });
            }
            else
                f.Add(new Finding
                {
                    Tone = "info", Title = "Hacé tu test de perfil para recomendaciones a medida",
                    Detail = "Con tu horizonte y tu tolerancia a las bajas, el diagnóstico compara tu cartera con una cartera recomendada para vos.",
                    Link = "/Perfil", LinkText = "Hacer el test (2 minutos)",
                });

            d.Findings = f.OrderBy(x => x.Order).ToList();
            d.Score = Math.Clamp(100 - f.Sum(x => x.Tone == "bad" ? 15 : x.Tone == "warn" ? 8 : 0), 20, 100);
            d.ScoreLabel = d.Score >= 85 ? "Bien armada" : d.Score >= 70 ? "Con algunos puntos a mejorar" : d.Score >= 50 ? "Necesita ajustes" : "Muy concentrada o desbalanceada";
            d.Overweight = d.Overweight.Distinct().ToList();
            return d;
        }

        private static readonly HashSet<string> IndexEtfs = new(StringComparer.OrdinalIgnoreCase) { "SPY", "QQQ", "VOO", "IVV", "VTI", "DIA" };
        private static readonly HashSet<string> MegaCaps = new(StringComparer.OrdinalIgnoreCase) { "AAPL", "MSFT", "NVDA", "AMZN", "GOOGL", "META", "AVGO", "TSLA", "BRKB" };

        private static List<Slice> Slices(IEnumerable<Pos> pos, Func<Pos, string> key)
        {
            var list = pos.ToList();
            var tot = list.Sum(p => p.W);
            if (tot <= 0) return new();
            return list.GroupBy(key).Select(g => new Slice(g.Key, g.Sum(p => p.W) / tot * 100, Slug(g.Key)))
                .OrderByDescending(s => s.Pct).ToList();
        }

        private static string Slug(string s) => Regex.Replace(s.ToLowerInvariant()
            .Replace('á', 'a').Replace('é', 'e').Replace('í', 'i').Replace('ó', 'o').Replace('ú', 'u'), "[^a-z0-9]+", "-").Trim('-');

        public static string TypeOf(string? tipo, string sym)
        {
            var t = (tipo ?? "").ToLowerInvariant();
            if (t.Contains("cedear")) return "CEDEARs";
            if (t.Contains("accion")) return "Acciones argentinas";
            if (t.Contains("letra") || t.Contains("lecap") || t.Contains("leca") || t.Contains("leacap")) return "Letras";
            if (t.Contains("obligacion") || t == "on") return "Obligaciones negociables";
            if (t.Contains("fondo") || t.Contains("fci")) return "Fondos (FCI)";
            if (t.Contains("caucion")) return "Cauciones";
            if (t.Contains("titulospublicos") || t.Contains("bono") || t.Contains("publico")) return "Bonos";
            return "Otros";
        }

        private static readonly Regex HardDollar = new(@"^(AL|GD|AE|AO|BP[OYJD]|BA37|CO26)\d", RegexOptions.Compiled);
        private static readonly Regex Cer = new(@"^(TX|TZX|DICP|PARP|CUAP|PR13|X\d)", RegexOptions.Compiled);
        private static readonly Regex Linked = new(@"^(TV|TZV|D\d\d[A-Z])", RegexOptions.Compiled);

        private static string ExposureOf(string type, string sym, string sector, bool usd)
        {
            switch (type)
            {
                case "CEDEARs": return sector == "Cripto" ? "Cripto" : "Dólar (exterior)";
                case "Acciones argentinas": return "Acciones argentinas";
                case "Obligaciones negociables": return "Dólar (Argentina)";
                case "Fondos (FCI)": return usd ? "Dólar (FCI)" : "Fondos (FCI)";
                case "Cauciones": return "Pesos tasa fija";
            }
            if (HardDollar.IsMatch(sym) || usd) return "Dólar (Argentina)";
            if (Linked.IsMatch(sym)) return "Dólar (Argentina)";
            if (Cer.IsMatch(sym)) return "Pesos CER";
            return type is "Bonos" or "Letras" ? "Pesos tasa fija" : "Otros";
        }
    }
}
