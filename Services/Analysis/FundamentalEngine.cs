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

        public static FundamentalReport Build(Asset asset, AlphaVantageOverviewResponse ov,
            string? incomeJson, string? balanceJson, string? cashJson, decimal? marketPrice)
        {
            using var _ = CultureScope.EsAr();
            var r = new FundamentalReport
            {
                Symbol = asset.Symbol,
                Name = string.IsNullOrWhiteSpace(ov.Name) ? asset.Name : ov.Name!,
                Group = asset.Group,
                Sector = Title(ov.Sector),
                Industry = Title(ov.Industry),
                Description = ov.Description,
                Currency = string.IsNullOrWhiteSpace(ov.Currency) ? "USD" : ov.Currency!,
            };
            var prof = ProfileFor(asset.Group, ov.Sector, ov.Industry);
            r.SectorPE = prof.FairPE;
            r.SectorEvEbitda = prof.FairEvEbitda;

            // ---------- OVERVIEW ----------
            r.MarketCap = N(ov.MarketCapitalization);
            var shares = N(ov.SharesOutstanding);
            r.Price = marketPrice ?? (r.MarketCap > 0 && shares > 0 ? r.MarketCap / shares : null);
            if (r.Price == null && N(ov.TrailingPE) > 0 && N(ov.DilutedEPSTTM) > 0) r.Price = N(ov.TrailingPE) * N(ov.DilutedEPSTTM);
            r.Beta = N(ov.Beta);
            r.High52 = N(ov.FiftyTwoWeekHigh);
            r.Low52 = N(ov.FiftyTwoWeekLow);
            r.TrailingPE = Pos(N(ov.TrailingPE) ?? N(ov.PERatio));
            r.ForwardPE = Pos(N(ov.ForwardPE));
            r.Peg = Pos(N(ov.PEGRatio));
            r.PriceToSales = Pos(N(ov.PriceToSalesRatioTTM));
            r.PriceToBook = Pos(N(ov.PriceToBookRatio));
            r.EvToEbitda = Pos(N(ov.EVToEBITDA));
            r.Roe = P(ov.ReturnOnEquityTTM);
            r.Roa = P(ov.ReturnOnAssetsTTM);
            r.OperatingMargin = P(ov.OperatingMarginTTM);
            r.NetMargin = P(ov.ProfitMargin);
            var revTtm = N(ov.RevenueTTM);
            var grossTtm = N(ov.GrossProfitTTM);
            if (revTtm > 0 && grossTtm.HasValue) r.GrossMargin = grossTtm / revTtm * 100;
            r.RevenueGrowthQ = P(ov.QuarterlyRevenueGrowthYOY);
            r.EpsGrowthQ = P(ov.QuarterlyEarningsGrowthYOY);
            r.DividendYield = P(ov.DividendYield);
            r.DebtToEquity = N(ov.DebtToEquity);
            r.CurrentRatio = N(ov.CurrentRatio);
            var dps = N(ov.DividendPerShare);
            var eps = N(ov.DilutedEPSTTM) ?? N(ov.EPS);
            r.PayoutRatio = P(ov.PayoutRatio) ?? (dps > 0 && eps > 0 ? dps / eps * 100 : null);
            r.AnalystTarget = Pos(N(ov.AnalystTargetPrice));
            int sb = I(ov.AnalystRatingStrongBuy), b = I(ov.AnalystRatingBuy), h = I(ov.AnalystRatingHold),
                se = I(ov.AnalystRatingSell), ss = I(ov.AnalystRatingStrongSell);
            r.AnalystCount = sb + b + h + se + ss;
            if (r.AnalystCount > 0) r.AnalystBullishPct = (decimal)(sb + b) / r.AnalystCount * 100;

            // ---------- Estados contables ----------
            decimal? fcfTtm = null, ebitda = N(ov.EBITDA);
            var income = Reports(incomeJson, "annualReports");
            var balance = Reports(balanceJson, "annualReports");
            var cash = Reports(cashJson, "annualReports");
            var cashQ = Reports(cashJson, "quarterlyReports");
            var balanceQ = Reports(balanceJson, "quarterlyReports");
            r.HasStatements = income.Count > 0 && balance.Count > 0 && cash.Count > 0;

            if (r.HasStatements)
            {
                // Historia anual (hasta 5 años, de más viejo a más nuevo)
                foreach (var inc in income.Take(5).Reverse())
                {
                    var year = Str(inc, "fiscalDateEnding");
                    var cfIdx = cash.FindIndex(c => Str(c, "fiscalDateEnding") == year);
                    var rev = F(inc, "totalRevenue");
                    r.History.Add(new FinancialYear
                    {
                        Year = year.Length >= 4 ? year[..4] : year,
                        Revenue = rev,
                        NetIncome = F(inc, "netIncome"),
                        FreeCashFlow = cfIdx >= 0 ? Fcf(cash[cfIdx]) : null,
                        OperatingMargin = rev > 0 ? F(inc, "operatingIncome") / rev * 100 : null,
                    });
                }

                if (income.Count >= 4)
                {
                    r.RevenueCagr3Y = Cagr(F(income[3], "totalRevenue"), F(income[0], "totalRevenue"), 3);
                    r.NetIncomeCagr3Y = Cagr(F(income[3], "netIncome"), F(income[0], "netIncome"), 3);
                }

                // FCF de los últimos 12 meses (4 trimestres) o, si no, del último año
                if (cashQ.Count >= 4 && cashQ.Take(4).All(q => F(q, "operatingCashflow").HasValue))
                    fcfTtm = cashQ.Take(4).Sum(q => Fcf(q) ?? 0);
                else fcfTtm = Fcf(cash[0]);

                if (revTtm > 0 && fcfTtm.HasValue) r.FcfMargin = fcfTtm / revTtm * 100;
                if (r.MarketCap > 0 && fcfTtm.HasValue) r.FcfYield = fcfTtm / r.MarketCap * 100;

                var bs = balanceQ.Count > 0 ? balanceQ[0] : balance[0];
                var equity = F(bs, "totalShareholderEquity");
                var debt = F(bs, "shortLongTermDebtTotal") ?? Sum(F(bs, "longTermDebt"), F(bs, "shortTermDebt"));
                var cashBs = F(bs, "cashAndShortTermInvestments") ?? F(bs, "cashAndCashEquivalentsAtCarryingValue");
                if (equity > 0 && debt.HasValue) r.DebtToEquity ??= debt / equity;
                var ca = F(bs, "totalCurrentAssets"); var cl = F(bs, "totalCurrentLiabilities");
                if (cl > 0 && ca.HasValue) r.CurrentRatio ??= ca / cl;
                if (debt.HasValue && cashBs.HasValue)
                {
                    var netDebt = debt.Value - cashBs.Value;
                    r.NetCash = netDebt < 0;
                    if (ebitda > 0) r.NetDebtToEbitda = netDebt / ebitda;
                }

                var inc0 = income[0];
                var ebit = F(inc0, "ebit") ?? F(inc0, "operatingIncome");
                var interest = F(inc0, "interestExpense");
                if (ebit.HasValue && interest > 0) r.InterestCoverage = ebit / interest;

                // ROIC aproximado = EBIT × (1 − tasa efectiva) / (deuda + patrimonio)
                var pretax = F(inc0, "incomeBeforeTax"); var tax = F(inc0, "incomeTaxExpense");
                var taxRate = pretax > 0 && tax.HasValue ? Math.Clamp(tax.Value / pretax.Value, 0, 0.4m) : 0.21m;
                var eqA = F(balance[0], "totalShareholderEquity");
                var debtA = F(balance[0], "shortLongTermDebtTotal") ?? Sum(F(balance[0], "longTermDebt"), F(balance[0], "shortTermDebt"));
                var invested = (eqA ?? 0) + (debtA ?? 0);
                if (ebit.HasValue && invested > 0 && !prof.Financial) r.Roic = ebit * (1 - taxRate) / invested * 100;

                // Variación de acciones en circulación (recompras = baja)
                if (balance.Count >= 2)
                {
                    var s0 = F(balance[0], "commonStockSharesOutstanding"); var s1 = F(balance[1], "commonStockSharesOutstanding");
                    if (s0 > 0 && s1 > 0) r.ShareCountChange = (s0 / s1 - 1) * 100;
                }
            }

            FairValue(r, prof, fcfTtm, shares);
            Score(r, prof);
            return r;
        }

        // ================= Valor razonable =================

        private static void FairValue(FundamentalReport r, SectorProfile prof, decimal? fcfTtm, decimal? shares)
        {
            var price = r.Price;
            var growth = r.RevenueCagr3Y ?? r.RevenueGrowthQ;

            // 1) Múltiplo del sector sobre la ganancia esperada
            if (price > 0)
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

            // 2) Flujo de fondos descontado simple (solo con FCF positivo y no financieras)
            if (!prof.Financial && fcfTtm > 0 && shares > 0)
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

        private static void Score(FundamentalReport r, SectorProfile prof)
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
            Seen(r.RevenueGrowthQ); Seen(r.EpsGrowthQ);
            if (r.RevenueGrowthQ.HasValue)
            {
                if (r.RevenueGrowthQ >= gx * 2) { g += 15; pos.Add($"Ventas creciendo {r.RevenueGrowthQ:0}% interanual."); }
                else if (r.RevenueGrowthQ >= gx) g += 8;
                else if (r.RevenueGrowthQ < 0) { g -= 12; neg.Add($"Ventas cayendo {Math.Abs(r.RevenueGrowthQ.Value):0.#}% interanual."); }
            }
            if (r.EpsGrowthQ.HasValue)
            {
                if (r.EpsGrowthQ >= 20) g += 10;
                else if (r.EpsGrowthQ >= 5) g += 4;
                else if (r.EpsGrowthQ < 0) { g -= 10; neg.Add($"Ganancia por acción cayendo {Math.Abs(r.EpsGrowthQ.Value):0}% interanual."); }
            }
            if (r.RevenueCagr3Y.HasValue)
            {
                if (r.RevenueCagr3Y >= gx) { g += 10; pos.Add($"Ventas crecieron {r.RevenueCagr3Y:0.#}% anual en 3 años."); }
                else if (r.RevenueCagr3Y < 0) g -= 10;
            }
            var growth = new Pillar { Name = "Crecimiento", Score = Clamp(g), Weight = 0.20m, Summary = $"esperado en el sector ~{gx:0}%" };

            // ---------- Valuación ----------
            decimal v = 50;
            var pe = r.ForwardPE ?? r.TrailingPE;
            Seen(pe);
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
            if (r.Upside.HasValue) v += r.Upside >= 20 ? 10 : r.Upside <= -20 ? -10 : 0;
            var valuation = new Pillar { Name = "Valuación", Score = Clamp(v), Weight = 0.25m };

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
