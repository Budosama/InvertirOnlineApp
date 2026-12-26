using System.Globalization;
using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Arma el reporte fundamental a partir del OVERVIEW de Alpha Vantage y, si están,
    /// de los estados contables (resultados, balance y flujo de fondos). No accede a la red.
    ///
    /// Puntaje = promedio ponderado de 5 pilares (0 a 100), con umbrales según el sector:
    ///   Calidad 25% · Valuación 25% · Crecimiento 20% · Salud financiera 20% · Accionista 10%.
    /// </summary>
    public static class FundamentalEngine
    {
        /// <summary>Referencias aproximadas por sector: P/E "normal", EV/EBITDA "normal", crecimiento esperado (%) y tasa de descuento.</summary>
        public record SectorProfile(string Name, decimal FairPE, decimal? FairEvEbitda, decimal Growth, decimal Discount, bool Financial = false);

        public static SectorProfile ProfileFor(string group, string? avSector, string? industry)
        {
            var s = (avSector ?? "").ToUpperInvariant();
            var ind = (industry ?? "").ToUpperInvariant();
            bool bank = s.Contains("FINANCE") || s.Contains("FINANCIAL") || ind.Contains("BANK") || ind.Contains("INSURANCE");
            if (group.StartsWith("Argentina")) return new("Argentina (ADR)", 10, 6, 10, 0.13m, bank);
            return group switch
            {
                "Tecnología" or "Software" or "Semiconductores" => new("Tecnología", 28, 20, 15, 0.09m),
                "Pagos y e-commerce" => new("Pagos y e-commerce", 28, 18, 15, 0.10m),
                "Consumo" => new("Consumo", 22, 15, 6, 0.08m),
                "Finanzas" => new("Finanzas", 13, null, 6, 0.09m, true),
                "Salud" => new("Salud", 20, 14, 7, 0.08m),
                "Industria" => new("Industria", 20, 13, 6, 0.09m),
                "Energía" => new("Energía", 12, 6, 4, 0.10m),
                "Automotriz" => new("Automotriz", 15, 10, 8, 0.10m),
                _ when bank => new("Finanzas", 13, null, 6, 0.09m, true),
                _ when s.Contains("TECHNOLOGY") => new("Tecnología", 28, 20, 15, 0.09m),
                _ when s.Contains("LIFE SCIENCES") => new("Salud", 20, 14, 7, 0.08m),
                _ when s.Contains("ENERGY") => new("Energía", 12, 6, 4, 0.10m),
                _ when s.Contains("REAL ESTATE") => new("Inmobiliario", 25, 18, 4, 0.08m),
                _ when s.Contains("TRADE") => new("Comercio y servicios", 22, 15, 7, 0.09m),
                _ when s.Contains("MANUFACTURING") => new("Industria", 20, 13, 6, 0.09m),
                _ => new("General", 20, 13, 7, 0.09m),
            };
        }

        /// <summary>Precio y rango del último año, de las velas diarias.</summary>
        public record MarketSnapshot(decimal Price, decimal? High52, decimal? Low52);

        /// <param name="sec">Estados contables de la SEC (fuente principal).</param>
        /// <param name="av">Resumen de Alpha Vantage, opcional: solo agrega analistas, P/E esperado, beta y descripción.</param>
        /// <param name="market">Precio actual en USD por unidad que cotiza (acción o ADR); null = sin valuación.</param>
        public static FundamentalReport Build(Asset asset, SecFundamentals sec, AlphaVantageOverviewResponse? av, MarketSnapshot? market)
        {
            using var _ = CultureScope.EsAr();
            var r = new FundamentalReport
            {
                Symbol = asset.Symbol,
                Name = Title(sec.Name),
                Group = asset.Group,
                Sector = Title(av?.Sector),
                Industry = Title(av?.Industry),
                Description = av?.Description,
                Currency = sec.Currency,
                Source = sec.ForeignFiler ? "SEC EDGAR (20-F, anual)" : "SEC EDGAR (10-K y 10-Q)",
                LastFiled = sec.LastFiled,
                LastForm = sec.LastForm,
            };
            var prof = ProfileFor(asset.Group, av?.Sector, av?.Industry);
            r.SectorPE = prof.FairPE;
            r.SectorEvEbitda = prof.FairEvEbitda;
            var notes = new List<string>();

            var t = sec.Ttm ?? sec.Annual.FirstOrDefault();
            // Para comparar, los dos períodos tienen que tener el mismo largo y estar a un año de distancia:
            // 12 meses contra los 12 anteriores, o si no, último año fiscal contra el anterior.
            var (gNow, gPrev) = sec.Ttm != null && sec.TtmPrior != null
                ? (sec.Ttm, sec.TtmPrior)
                : (sec.Annual.FirstOrDefault(), sec.Annual.Skip(1).FirstOrDefault());
            var b = sec.Balance;
            if (t == null)
            {
                r.Error = "La SEC no tiene estados contables recientes para esta empresa.";
                return r;
            }
            r.NetIncomeTtm = t.NetIncome;
            if (asset.Symbol == "BRKB")
                notes.Add("En Berkshire la ganancia contable incluye la suba o baja de su cartera de acciones: el P/E puede engañar; mirá más el precio sobre valor libro.");
            r.PeriodLabel = sec.Ttm != null ? $"12 meses al {t.End:dd/MM/yyyy}" : $"año fiscal {t.End:yyyy}";

            // ---------- Calidad ----------
            if (t.Revenue > 0)
            {
                if (t.GrossProfit.HasValue) r.GrossMargin = t.GrossProfit / t.Revenue * 100;
                if (t.OperatingIncome.HasValue) r.OperatingMargin = t.OperatingIncome / t.Revenue * 100;
                if (t.NetIncome.HasValue) r.NetMargin = t.NetIncome / t.Revenue * 100;
                if (t.FreeCashFlow.HasValue) r.FcfMargin = t.FreeCashFlow / t.Revenue * 100;
            }
            var avgEquity = b?.Equity > 0 && sec.BalancePrior?.Equity > 0 ? (b.Equity + sec.BalancePrior.Equity) / 2 : b?.Equity;
            if (t.NetIncome.HasValue && avgEquity > 0) r.Roe = t.NetIncome / avgEquity * 100;
            if (t.NetIncome.HasValue && b?.Assets > 0) r.Roa = t.NetIncome / b.Assets * 100;
            var ebit = t.OperatingIncome;
            var taxRate = t.PretaxIncome > 0 && t.IncomeTax.HasValue ? Math.Clamp(t.IncomeTax.Value / t.PretaxIncome.Value, 0, 0.4m) : 0.21m;
            var invested = (b?.Equity ?? 0) + (b?.Debt ?? 0);
            if (ebit.HasValue && invested > 0 && !prof.Financial) r.Roic = ebit * (1 - taxRate) / invested * 100;

            // ---------- Crecimiento (12 meses contra los 12 anteriores) ----------
            bool inflationary = sec.Currency is "ARS";
            if (!inflationary)
            {
                if (gNow?.Revenue > 0 && gPrev?.Revenue > 0) r.RevenueGrowth = (gNow.Revenue / gPrev.Revenue - 1) * 100;
                if (gNow?.EpsDiluted.HasValue == true && gPrev?.EpsDiluted > 0) r.EpsGrowth = (gNow.EpsDiluted / gPrev.EpsDiluted - 1) * 100;
                else if (gNow?.NetIncome.HasValue == true && gPrev?.NetIncome > 0) r.EpsGrowth = (gNow.NetIncome / gPrev.NetIncome - 1) * 100;
                if (sec.Annual.Count >= 4)
                {
                    r.RevenueCagr3Y = Cagr(sec.Annual[3].Revenue, sec.Annual[0].Revenue, 3);
                    r.NetIncomeCagr3Y = Cagr(sec.Annual[3].NetIncome, sec.Annual[0].NetIncome, 3);
                }
            }
            else notes.Add("Reporta en pesos argentinos: el crecimiento nominal está distorsionado por la inflación y no se puntúa.");

            // ---------- Salud financiera ----------
            if (b != null)
            {
                if (b.Equity > 0 && b.Debt.HasValue) r.DebtToEquity = b.Debt / b.Equity;
                if (b.CurrentLiabilities > 0 && b.CurrentAssets.HasValue) r.CurrentRatio = b.CurrentAssets / b.CurrentLiabilities;
                if (b.Debt.HasValue && b.Cash.HasValue)
                {
                    var netDebt = b.Debt.Value - b.Cash.Value;
                    r.NetCash = netDebt < 0;
                    if (t.Ebitda > 0) r.NetDebtToEbitda = netDebt / t.Ebitda;
                }
            }
            if (ebit.HasValue && t.InterestExpense > 0) r.InterestCoverage = ebit / t.InterestExpense;

            // ---------- Accionista ----------
            if (t.DividendsPaid.HasValue && t.NetIncome > 0) r.PayoutRatio = Math.Abs(t.DividendsPaid.Value) / t.NetIncome * 100;
            if (gNow?.DilutedShares > 0 && gPrev?.DilutedShares > 0) r.ShareCountChange = (gNow.DilutedShares / gPrev.DilutedShares - 1) * 100;
            else if (b?.SharesOutstanding > 0 && sec.BalancePrior?.SharesOutstanding > 0)
                r.ShareCountChange = (b.SharesOutstanding / sec.BalancePrior.SharesOutstanding - 1) * 100;

            // ---------- Historia ----------
            foreach (var y in sec.Annual.Take(5).Reverse())
                r.History.Add(new FinancialYear
                {
                    Year = y.Label, Revenue = y.Revenue, NetIncome = y.NetIncome, FreeCashFlow = y.FreeCashFlow,
                    OperatingMargin = y.Revenue > 0 && y.OperatingIncome.HasValue ? y.OperatingIncome / y.Revenue * 100 : null,
                });
            r.HasStatements = true;

            // ---------- Mercado y valuación ----------
            // Valor de mercado = precio de la unidad que cotiza × cantidad de unidades. Para ADRs y clases de
            // acciones hace falta saber cuántas acciones representa cada unidad; si no se sabe, no se valúa.
            // Acciones: las informadas en la carátula del último informe, salvo que difieran mucho de las
            // diluidas promedio (pasa con varias clases de acciones, como Visa): ahí se usan las diluidas,
            // que son las mismas con las que la empresa calcula su ganancia por acción.
            decimal? sharesOut = b?.SharesOutstanding, sharesDil = t.DilutedShares;
            bool sharesAgree = sharesOut > 0 && sharesDil > 0 && Math.Abs(sharesOut.Value / sharesDil.Value - 1) <= 0.15m;
            decimal? shares = sharesOut > 0 && sharesDil > 0 && !sharesAgree ? sharesDil : sharesOut ?? sharesDil;
            decimal? units = shares.HasValue && asset.SharesPerUnit.HasValue ? shares / asset.SharesPerUnit.Value : null;
            if (market != null)
            {
                r.Price = market.Price; r.High52 = market.High52; r.Low52 = market.Low52;
                if (units > 0) r.MarketCap = market.Price * units;
            }
            // Empresas extranjeras (20-F) suelen cotizar como ADR: sin la relación ADR/acción verificada no se valúa.
            bool reliable = r.MarketCap > 0 && sec.Currency == "USD" && (!sec.ForeignFiler || asset.RatioVerified);
            if (reliable)
            {
                if (t.NetIncome > 0 && t.EpsDiluted > 0)
                {
                    // Control cruzado: P/E por valor de mercado y por ganancia por acción tienen que coincidir.
                    var pe1 = r.MarketCap!.Value / t.NetIncome.Value;
                    var pe2 = market!.Price / (t.EpsDiluted.Value * asset.SharesPerUnit!.Value);
                    if (pe1 < 1.5m || pe1 > 1000 || Math.Abs(pe1 / pe2 - 1) > 0.35m) reliable = false;
                }
                // Sin ganancia por acción informada no hay con qué controlar: solo se confía si las dos
                // cantidades de acciones (carátula y diluidas) coinciden.
                else if (!sharesAgree) reliable = false;
            }
            if (market == null) notes.Add("Sin precio actual (Twelve Data): no se calcula la valuación.");
            else if (sec.Currency != "USD") notes.Add($"Reporta en {sec.Currency}: los múltiplos de valuación no se calculan para no mezclar monedas.");
            else if (!reliable) notes.Add("No se pudo vincular el precio con la cantidad de acciones (ADR o varias clases de acciones): no se calcula la valuación.");

            if (reliable)
            {
                var mc = r.MarketCap!.Value;
                if (t.NetIncome > 0) r.TrailingPE = mc / t.NetIncome;
                if (t.Revenue > 0) r.PriceToSales = mc / t.Revenue;
                if (b?.Equity > 0) r.PriceToBook = mc / b.Equity;
                var ev = mc + (b?.Debt ?? 0) - (b?.Cash ?? 0);
                if (t.Ebitda > 0) r.EvToEbitda = ev / t.Ebitda;
                if (t.FreeCashFlow.HasValue) r.FcfYield = t.FreeCashFlow / mc * 100;
                if (t.DividendsPaid.HasValue) r.DividendYield = Math.Abs(t.DividendsPaid.Value) / mc * 100;
                var g = r.NetIncomeCagr3Y ?? r.EpsGrowth;
                if (r.TrailingPE > 0 && g > 0) r.Peg = r.TrailingPE / g;
            }
            else { r.MarketCap = null; }

            // ---------- Alpha Vantage (opcional) ----------
            if (av != null)
            {
                var fpe = Pos(N(av.ForwardPE));
                if (reliable && fpe.HasValue) r.ForwardPE = fpe;
                r.Beta = N(av.Beta);
                r.AnalystTarget = Pos(N(av.AnalystTargetPrice));
                int sb = I(av.AnalystRatingStrongBuy), bb = I(av.AnalystRatingBuy), h = I(av.AnalystRatingHold),
                    se = I(av.AnalystRatingSell), ss = I(av.AnalystRatingStrongSell);
                r.AnalystCount = sb + bb + h + se + ss;
                if (r.AnalystCount > 0) r.AnalystBullishPct = (decimal)(sb + bb) / r.AnalystCount * 100;
            }

            r.ValuationReliable = reliable;
            r.Notice = notes.Count > 0 ? string.Join(" ", notes) : null;
            var unitsForDcf = reliable ? units : null;
            FairValue(r, prof, t.FreeCashFlow, unitsForDcf);
            Score(r, prof, inflationary);
            return r;
        }

        // ================= Valor razonable =================

        private static void FairValue(FundamentalReport r, SectorProfile prof, decimal? fcfTtm, decimal? shares)
        {
            var price = r.Price;
            var growth = r.RevenueCagr3Y ?? r.RevenueGrowth;

            // 1) Múltiplo del sector sobre la ganancia esperada
            if (price > 0 && r.ValuationReliable)
            {
                decimal? epsFwd = r.ForwardPE > 0 ? price / r.ForwardPE : r.TrailingPE > 0 ? price / r.TrailingPE : null;
                if (epsFwd > 0)
                {
                    var pe = prof.FairPE;
                    if (growth > prof.Growth * 2) pe *= 1.2m;
                    else if (growth < 0) pe *= 0.8m;
                    r.FairValueMethods.Add(new FairValueMethod
                    {
                        Name = "Múltiplo del sector",
                        Value = epsFwd.Value * pe,
                        Note = $"ganancia esperada por acción × P/E {pe:0.#} ({prof.Name})",
                    });
                }
            }

            // 2) Flujo de fondos descontado simple (solo con FCF positivo y no financieras).
            // Si el flujo libre supera por mucho a la ganancia (fintech que capta depósitos o da créditos,
            // como MercadoLibre o Nu), ese flujo no es caja disponible para el accionista: se omite.
            bool fcfInflated = fcfTtm > 0 && r.NetIncomeTtm > 0 && fcfTtm > 2.5m * r.NetIncomeTtm;
            if (fcfInflated)
            {
                r.FcfYield = null; // tampoco se usa para puntuar la valuación
            }
            if (fcfInflated)
                r.FairValueNotes.Add("Se omitió el flujo de fondos descontado: el flujo libre es más de 2,5 veces la ganancia neta (suele pasar en empresas con negocio financiero) y exageraría el valor.");
            if (!prof.Financial && fcfTtm > 0 && shares > 0 && !fcfInflated)
            {
                var g1 = Math.Clamp((growth ?? prof.Growth) / 100, 0, 0.15m);
                var rate = prof.Discount;
                const decimal terminal = 0.03m;
                decimal fcf = fcfTtm.Value / shares.Value, pv = 0;
                for (int y = 1; y <= 10; y++)
                {
                    var g = y <= 5 ? g1 : g1 + (terminal - g1) * (y - 5) / 5;
                    fcf *= 1 + g;
                    pv += fcf / Pow(1 + rate, y);
                }
                var tv = fcf * (1 + terminal) / (rate - terminal);
                pv += tv / Pow(1 + rate, 10);
                r.FairValueMethods.Add(new FairValueMethod
                {
                    Name = "Flujo de fondos descontado",
                    Value = pv,
                    Note = $"FCF crece {g1 * 100:0.#}% 5 años, baja a 3%; descuento {rate * 100:0}%",
                });
            }

            // 3) Precio objetivo promedio de los analistas
            if (r.AnalystTarget > 0 && r.AnalystCount >= 3)
                r.FairValueMethods.Add(new FairValueMethod
                {
                    Name = "Consenso de analistas",
                    Value = r.AnalystTarget.Value,
                    Note = $"{r.AnalystCount} analistas, {r.AnalystBullishPct:0}% recomienda comprar",
                });

            if (r.FairValueMethods.Count > 0 && price > 0)
            {
                var vals = r.FairValueMethods.Select(m => m.Value).OrderBy(v => v).ToList();
                r.FairValue = vals.Count % 2 == 1 ? vals[vals.Count / 2] : (vals[vals.Count / 2 - 1] + vals[vals.Count / 2]) / 2;
                r.Upside = (r.FairValue / price - 1) * 100;
                // Si los métodos dan valores muy distintos, el promedio no significa mucho.
                r.FairValueUncertain = vals.Count >= 2 && vals[0] > 0 && vals[^1] / vals[0] > 1.8m;
                if (r.FairValueUncertain)
                {
                    r.ValuationLabel = "Incierta";
                    r.FairValueNotes.Add($"Los métodos no coinciden (de {vals[0]:0} a {vals[^1]:0}): tomá el valor razonable con mucha cautela.");
                    return;
                }
                // Con un solo método no hay con qué contrastar: una diferencia enorme es más probable que sea un supuesto que no aplica.
                if (vals.Count == 1 && Math.Abs(r.Upside!.Value) > 50)
                {
                    r.FairValueUncertain = true;
                    r.ValuationLabel = "Incierta";
                    r.FairValueNotes.Add($"Solo se pudo usar un método ({r.FairValueMethods[0].Name.ToLowerInvariant()}) y da una diferencia de {r.Upside:0}% con el precio: no alcanza para confiar.");
                    return;
                }
                r.ValuationLabel = r.Upside switch
                {
                    >= 25 => "Barata",
                    >= 8 => "Algo barata",
                    > -8 => "Precio razonable",
                    > -25 => "Algo cara",
                    _ => "Cara",
                };
            }
        }

        private static decimal Pow(decimal b, int e) { decimal x = 1; for (int i = 0; i < e; i++) x *= b; return x; }

        // ================= Puntaje =================

        private static int Clamp(decimal v) => (int)Math.Round(Math.Max(0, Math.Min(100, v)));

        private static void Score(FundamentalReport r, SectorProfile prof, bool inflationary)
        {
            var pos = r.Positives; var neg = r.Negatives;
            int have = 0, expected = 0;
            void Seen(decimal? v) { expected++; if (v.HasValue) have++; }

            // ---------- Calidad ----------
            decimal q = 50;
            Seen(r.Roe); Seen(r.OperatingMargin); Seen(r.NetMargin);
            if (r.Roe.HasValue && r.Roe < 300)
            {
                if (r.Roe >= 25) { q += 15; pos.Add($"Rentabilidad sobre el patrimonio muy alta (ROE {r.Roe:0}%)."); }
                else if (r.Roe >= 15) q += 8;
                else if (r.Roe < 8) { q -= 10; neg.Add($"ROE bajo ({r.Roe:0.#}%)."); }
            }
            if (r.OperatingMargin.HasValue)
            {
                if (r.OperatingMargin >= 25) { q += 12; pos.Add($"Margen operativo alto ({r.OperatingMargin:0}%): negocio con poder de precio."); }
                else if (r.OperatingMargin >= 15) q += 6;
                else if (r.OperatingMargin < 0) { q -= 20; neg.Add("Pierde plata en su operación (margen operativo negativo)."); }
                else if (r.OperatingMargin < 5) q -= 10;
            }
            if (r.NetMargin < 0) q -= 10;
            if (!prof.Financial)
            {
                Seen(r.Roic);
                if (r.Roic >= 15) { q += 10; pos.Add($"Retorno sobre el capital invertido de {r.Roic:0}% (crea valor)."); }
                else if (r.Roic.HasValue && r.Roic < 6) { q -= 8; neg.Add($"Retorno sobre el capital bajo ({r.Roic:0.#}%)."); }
                if (r.History.Count >= 3)
                {
                    var last3 = r.History.TakeLast(3).ToList();
                    if (last3.All(y => y.FreeCashFlow > 0)) { q += 8; pos.Add("Generó flujo de fondos libre positivo los últimos 3 años."); }
                    else if (last3[^1].FreeCashFlow < 0) { q -= 10; neg.Add("Flujo de fondos libre negativo en el último año."); }
                }
            }
            var quality = new Pillar { Name = "Calidad", Score = Clamp(q), Weight = 0.25m };

            // ---------- Crecimiento ----------
            decimal g = 50; var gx = prof.Growth;
            if (!inflationary) { Seen(r.RevenueGrowth); Seen(r.EpsGrowth); }
            if (r.RevenueGrowth.HasValue)
            {
                if (r.RevenueGrowth >= gx * 2) { g += 15; pos.Add($"Ventas creciendo {r.RevenueGrowth:0}% interanual."); }
                else if (r.RevenueGrowth >= gx) g += 8;
                else if (r.RevenueGrowth < 0) { g -= 12; neg.Add($"Ventas cayendo {Math.Abs(r.RevenueGrowth.Value):0.#}% interanual."); }
            }
            if (r.EpsGrowth.HasValue)
            {
                if (r.EpsGrowth >= 20) g += 10;
                else if (r.EpsGrowth >= 5) g += 4;
                else if (r.EpsGrowth < 0) { g -= 10; neg.Add($"Ganancia por acción cayendo {Math.Abs(r.EpsGrowth.Value):0}% interanual."); }
            }
            if (r.RevenueCagr3Y.HasValue)
            {
                if (r.RevenueCagr3Y >= gx) { g += 10; pos.Add($"Ventas crecieron {r.RevenueCagr3Y:0.#}% anual en 3 años."); }
                else if (r.RevenueCagr3Y < 0) g -= 10;
            }
            var growth = inflationary
                ? new Pillar { Name = "Crecimiento", Score = null, Weight = 0.20m, Summary = "en pesos: distorsionado por inflación, se excluye" }
                : new Pillar { Name = "Crecimiento", Score = Clamp(g), Weight = 0.20m, Summary = $"esperado en el sector ~{gx:0}%" };

            // ---------- Valuación ----------
            decimal v = 50;
            var pe = r.ForwardPE ?? r.TrailingPE;
            if (r.ValuationReliable) Seen(pe);
            if (pe.HasValue)
            {
                var ratio = pe.Value / prof.FairPE;
                v += ratio <= 0.8m ? 18 : ratio <= 1m ? 10 : ratio <= 1.3m ? 0 : ratio <= 1.8m ? -10 : -18;
                if (ratio <= 0.8m) pos.Add($"P/E {pe:0.#} por debajo de lo normal en su sector (~{prof.FairPE:0}).");
                else if (ratio > 1.8m) neg.Add($"P/E {pe:0.#}: muy por encima de lo normal en su sector (~{prof.FairPE:0}).");
            }
            else if (r.NetMargin < 0)
            {
                v -= 10;
                if (r.PriceToSales > 8) { v -= 8; neg.Add($"Sin ganancias y cotiza a {r.PriceToSales:0.#} veces sus ventas."); }
            }
            if (r.Peg.HasValue) v += r.Peg <= 1 ? 10 : r.Peg <= 2 ? 3 : r.Peg > 3 ? -8 : 0;
            if (prof.FairEvEbitda.HasValue && r.EvToEbitda.HasValue)
            {
                var er = r.EvToEbitda.Value / prof.FairEvEbitda.Value;
                v += er <= 0.8m ? 8 : er > 1.5m ? -8 : 0;
            }
            if (r.FcfYield.HasValue)
            {
                v += r.FcfYield >= 6 ? 10 : r.FcfYield >= 4 ? 5 : r.FcfYield < 1.5m ? -5 : 0;
                if (r.FcfYield >= 6) pos.Add($"Rinde {r.FcfYield:0.#}% en flujo de fondos libre sobre su valor de mercado.");
            }
            if (r.Upside.HasValue && !r.FairValueUncertain) v += r.Upside >= 20 ? 10 : r.Upside <= -20 ? -10 : 0;
            var valuation = r.ValuationReliable || r.Upside.HasValue
                ? new Pillar { Name = "Valuación", Score = Clamp(v), Weight = 0.25m, Summary = r.ValuationReliable ? "" : "solo consenso de analistas" }
                : new Pillar { Name = "Valuación", Score = null, Weight = 0.25m, Summary = "sin precio vinculable: se excluye" };

            // ---------- Salud financiera ----------
            Pillar health;
            if (prof.Financial)
            {
                health = new Pillar { Name = "Salud financiera", Score = null, Weight = 0.20m, Summary = "en bancos y aseguradoras la deuda no se mide igual: se excluye" };
            }
            else
            {
                decimal hs = 50; bool any = false;
                if (r.DebtToEquity.HasValue && r.DebtToEquity >= 0)
                {
                    any = true;
                    hs += r.DebtToEquity <= 0.5m ? 15 : r.DebtToEquity <= 1 ? 8 : r.DebtToEquity > 2 ? -12 : 0;
                    if (r.DebtToEquity > 2) neg.Add($"Deuda alta: {r.DebtToEquity:0.#} veces su patrimonio.");
                }
                if (r.NetCash) { any = true; hs += 15; pos.Add("Tiene más caja que deuda."); }
                else if (r.NetDebtToEbitda.HasValue)
                {
                    any = true;
                    hs += r.NetDebtToEbitda <= 1 ? 12 : r.NetDebtToEbitda <= 2.5m ? 4 : r.NetDebtToEbitda > 4 ? -15 : 0;
                    if (r.NetDebtToEbitda > 4) neg.Add($"Deuda neta de {r.NetDebtToEbitda:0.#} años de EBITDA.");
                }
                if (r.CurrentRatio.HasValue) { any = true; hs += r.CurrentRatio >= 1.5m ? 8 : r.CurrentRatio < 1 ? -8 : 0; }
                if (r.InterestCoverage.HasValue)
                {
                    any = true;
                    hs += r.InterestCoverage >= 10 ? 8 : r.InterestCoverage < 3 ? -12 : 0;
                    if (r.InterestCoverage < 3) neg.Add($"La ganancia operativa cubre solo {r.InterestCoverage:0.#} veces los intereses.");
                }
                expected++; if (any) have++;
                health = new Pillar { Name = "Salud financiera", Score = any ? Clamp(hs) : null, Weight = 0.20m, Summary = any ? "" : "faltan datos del balance" };
            }

            // ---------- Accionista ----------
            decimal a = 50;
            if (r.DividendYield > 0)
            {
                a += r.DividendYield >= 1 && r.DividendYield <= 6 ? 10 : r.DividendYield > 8 ? -5 : 3;
                if (r.DividendYield > 8) neg.Add($"Dividendo de {r.DividendYield:0.#}%: tan alto que puede no ser sostenible.");
            }
            if (r.PayoutRatio.HasValue) a += r.PayoutRatio <= 60 ? 5 : r.PayoutRatio > 100 ? -10 : 0;
            if (r.ShareCountChange.HasValue)
            {
                if (r.ShareCountChange <= -1) { a += 12; pos.Add($"Recompra acciones ({r.ShareCountChange:0.#}% de acciones en un año)."); }
                else if (r.ShareCountChange >= 3) { a -= 12; neg.Add($"Diluye a los accionistas (+{r.ShareCountChange:0.#}% acciones en un año)."); }
            }
            var holder = new Pillar { Name = "Accionista", Score = Clamp(a), Weight = 0.10m, Summary = "dividendos y recompras" };

            r.Pillars = new List<Pillar> { quality, valuation, growth, health, holder };
            var valid = r.Pillars.Where(p => p.Score.HasValue).ToList();
            var wsum = valid.Sum(p => p.Weight);
            r.Score = wsum == 0 ? 0 : Clamp(valid.Sum(p => p.Score!.Value * p.Weight) / wsum);
            r.Confidence = expected == 0 ? 0 : (int)Math.Round(100m * have / expected);

            if (r.Confidence < 40)
            {
                r.Verdict = "Datos insuficientes";
                r.VerdictTone = "muted";
                return;
            }
            (r.Verdict, r.VerdictTone) = r.Score switch
            {
                >= 70 => ("Empresa sólida", "good"),
                >= 55 => ("Buena empresa", "good"),
                >= 45 => ("Regular", "neutral"),
                >= 35 => ("Débil", "warn"),
                _ => ("Muy débil", "bad"),
            };
        }

        // ================= Helpers =================

        private static decimal? N(string? s) =>
            string.IsNullOrWhiteSpace(s) || s is "None" or "-" ? null :
            decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

        private static decimal? P(string? s) => N(s) * 100;
        private static decimal? Pos(decimal? d) => d > 0 ? d : null;
        private static int I(string? s) => (int)(N(s) ?? 0);
        private static decimal? Sum(decimal? a, decimal? b) => a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;

        private static decimal? Cagr(decimal? from, decimal? to, int years)
        {
            if (!(from > 0) || !(to > 0)) return null;
            return (decimal)(Math.Pow((double)(to!.Value / from!.Value), 1.0 / years) - 1) * 100;
        }

        private static decimal? Fcf(JsonElement cf)
        {
            var ocf = F(cf, "operatingCashflow");
            var capex = F(cf, "capitalExpenditures");
            if (!ocf.HasValue) return null;
            return ocf - Math.Abs(capex ?? 0);
        }

        private static string Title(string? s) =>
            string.IsNullOrWhiteSpace(s) ? "" : CultureInfo.GetCultureInfo("es-AR").TextInfo.ToTitleCase(s.ToLowerInvariant());

        private static List<JsonElement> Reports(string? json, string prop)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return new();
                // Clone para poder usar los elementos después de liberar el documento
                return arr.EnumerateArray().Select(e => e.Clone()).ToList();
            }
            catch { return new(); }
        }

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

        private static decimal? F(JsonElement e, string name) => N(Str(e, name));
    }
}
