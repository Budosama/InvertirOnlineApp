using System.Globalization;
using System.Text.Json;
using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Convierte el JSON "companyfacts" de la SEC en <see cref="SecFundamentals"/>. No accede a la red.
    ///
    /// Cómo se arma cada cifra:
    /// - Cada dato puede venir con distintos nombres (conceptos) según la empresa: se prueba una lista
    ///   y se usa el concepto con el dato más reciente.
    /// - Un mismo período aparece repetido en varios informes (como comparativo): se queda el último presentado.
    /// - Últimos 12 meses = último año fiscal + acumulado del año en curso − acumulado del mismo período del año anterior.
    /// - Empresas extranjeras (20-F) solo presentan datos anuales: ahí los 12 meses son el último año.
    /// </summary>
    public static class XbrlExtractor
    {
        private record Fact(DateTime? Start, DateTime End, decimal Val, string Form, DateTime Filed)
        {
            public int Days => Start.HasValue ? (End - Start.Value).Days : 0;
        }

        // Conceptos de resultados y flujo de fondos (duración)
        private static readonly string[] Revenue = { "RevenueFromContractWithCustomerExcludingAssessedTax", "Revenues", "SalesRevenueNet",
            "RevenueFromContractWithCustomerIncludingAssessedTax", "RevenuesNetOfInterestExpense", "Revenue", "RevenueFromContractsWithCustomers" };
        private static readonly string[] GrossProfit = { "GrossProfit" };
        // Si no informan la ganancia bruta (Meta, por ejemplo), se calcula como ventas − costo de ventas
        private static readonly string[] CostOfRevenue = { "CostOfRevenue", "CostOfGoodsAndServicesSold", "CostOfGoodsSold", "CostOfSales" };
        private static readonly string[] OperatingIncome = { "OperatingIncomeLoss", "ProfitLossFromOperatingActivities" };
        private static readonly string[] NetIncome = { "NetIncomeLoss", "NetIncomeLossAvailableToCommonStockholdersBasic", "ProfitLossAttributableToOwnersOfParent", "ProfitLoss" };
        private static readonly string[] Eps = { "EarningsPerShareDiluted", "EarningsPerShareBasicAndDiluted", "EarningsPerShareBasic", "DilutedEarningsPerShare", "BasicAndDilutedEarningsPerShare", "BasicEarningsPerShare" };
        private static readonly string[] Ocf = { "NetCashProvidedByUsedInOperatingActivities", "NetCashProvidedByUsedInOperatingActivitiesContinuingOperations", "CashFlowsFromUsedInOperatingActivities" };
        private static readonly string[] Capex = { "PaymentsToAcquirePropertyPlantAndEquipment", "PaymentsToAcquireProductiveAssets", "PaymentsForCapitalImprovements",
            "PurchaseOfPropertyPlantAndEquipmentClassifiedAsInvestingActivities", "PurchaseOfPropertyPlantAndEquipment" };
        private static readonly string[] DandA = { "DepreciationDepletionAndAmortization", "DepreciationAndAmortization", "DepreciationAmortizationAndAccretionNet",
            "DepreciationAndAmortisationExpense", "DepreciationAmortisationAndImpairmentLossReversalOfImpairmentLossRecognisedInProfitOrLoss" };
        private static readonly string[] Interest = { "InterestExpense", "InterestExpenseNonoperating", "InterestExpenseDebt", "InterestAndDebtExpense", "FinanceCosts" };
        private static readonly string[] Pretax = { "IncomeLossFromContinuingOperationsBeforeIncomeTaxesExtraordinaryItemsNoncontrollingInterest",
            "IncomeLossFromContinuingOperationsBeforeIncomeTaxesMinorityInterestAndIncomeLossFromEquityMethodInvestments", "ProfitLossBeforeTax" };
        private static readonly string[] Tax = { "IncomeTaxExpenseBenefit", "IncomeTaxExpenseContinuingOperations" };
        private static readonly string[] Dividends = { "PaymentsOfDividends", "PaymentsOfDividendsCommonStock", "DividendsPaid", "DividendsPaidClassifiedAsFinancingActivities" };
        private static readonly string[] Buybacks = { "PaymentsForRepurchaseOfCommonStock", "PaymentsToAcquireOrRedeemEntitysShares" };
        private static readonly string[] DilutedShares = { "WeightedAverageNumberOfDilutedSharesOutstanding", "WeightedAverageNumberOfShareOutstandingBasicAndDiluted",
            "AdjustedWeightedAverageShares", "WeightedAverageShares" };

        // Conceptos de balance (a una fecha)
        private static readonly string[] Equity = { "StockholdersEquity", "StockholdersEquityIncludingPortionAttributableToNoncontrollingInterest", "EquityAttributableToOwnersOfParent", "Equity" };
        private static readonly string[] Assets = { "Assets" };
        private static readonly string[] CurAssets = { "AssetsCurrent", "CurrentAssets" };
        private static readonly string[] CurLiab = { "LiabilitiesCurrent", "CurrentLiabilities" };
        private static readonly string[] Cash = { "CashAndCashEquivalentsAtCarryingValue", "CashCashEquivalentsRestrictedCashAndRestrictedCashEquivalents", "CashAndCashEquivalents", "Cash" };
        private static readonly string[] StInvest = { "ShortTermInvestments", "MarketableSecuritiesCurrent", "AvailableForSaleSecuritiesDebtSecuritiesCurrent", "CurrentFinancialAssetsAtFairValueThroughProfitOrLoss" };
        private static readonly string[] DebtTotal = { "LongTermDebt", "DebtLongtermAndShorttermCombinedAmount", "LongTermDebtAndCapitalLeaseObligationsIncludingCurrentMaturities", "Borrowings" };
        private static readonly string[] DebtNonCurrent = { "LongTermDebtNoncurrent", "LongTermDebtAndCapitalLeaseObligations", "LongtermBorrowings", "NoncurrentPortionOfNoncurrentBorrowings" };
        private static readonly string[] DebtCurrent = { "LongTermDebtCurrent", "DebtCurrent", "LongTermDebtAndCapitalLeaseObligationsCurrent", "CurrentPortionOfLongtermBorrowings", "CurrentBorrowingsAndCurrentPortionOfNoncurrentBorrowings" };
        private static readonly string[] ShortBorrow = { "ShortTermBorrowings", "CommercialPaper", "ShorttermBorrowings" };
        private static readonly string[] SharesOut = { "CommonStockSharesOutstanding", "NumberOfSharesOutstanding" };

        public static SecFundamentals Extract(JsonElement root, string ticker)
        {
            var r = new SecFundamentals
            {
                Ticker = ticker,
                Cik = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("cik", out var cik) && cik.ValueKind == JsonValueKind.Number && cik.TryGetInt32(out var c) ? c : 0,
                Name = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("entityName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? ticker : ticker,
            };
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("facts", out var facts) || facts.ValueKind != JsonValueKind.Object) return r;

            // Taxonomía principal: la que tenga la ganancia neta o las ventas más recientes. Algunas empresas
            // extranjeras tienen restos viejos de US GAAP y datos actuales en IFRS (o al revés).
            JsonElement tax = default;
            DateTime bestTax = DateTime.MinValue;
            foreach (var name in new[] { "us-gaap", "ifrs-full" })
            {
                if (!facts.TryGetProperty(name, out var candidate) || candidate.ValueKind != JsonValueKind.Object) continue;
                var (_, latest) = DetectCurrency(candidate);
                if (latest > bestTax) { tax = candidate; bestTax = latest; r.Taxonomy = name; }
            }
            if (tax.ValueKind != JsonValueKind.Object) return r;

            // Moneda: la de los datos más recientes (YPF reportaba en pesos hasta 2021 y en dólares desde 2022).
            r.Currency = DetectCurrency(tax).currency;
            var money = r.Currency;
            var perShare = money + "/shares";

            var netIncomeFacts = Pick(tax, NetIncome, money);
            r.ForeignFiler = netIncomeFacts.Count > 0 && netIncomeFacts.All(f => f.Form is "20-F" or "40-F" or "20-F/A" or "40-F/A");
            var last = netIncomeFacts.OrderByDescending(f => f.Filed).FirstOrDefault();
            r.LastFiled = last?.Filed; r.LastForm = last?.Form;

            var series = new Dictionary<string, List<Fact>>
            {
                ["rev"] = Pick(tax, Revenue, money), ["gp"] = Pick(tax, GrossProfit, money), ["op"] = Pick(tax, OperatingIncome, money),
                ["ni"] = netIncomeFacts, ["eps"] = Pick(tax, Eps, perShare), ["ocf"] = Pick(tax, Ocf, money), ["capex"] = Pick(tax, Capex, money),
                ["da"] = Pick(tax, DandA, money), ["int"] = Pick(tax, Interest, money), ["pre"] = Pick(tax, Pretax, money), ["tax"] = Pick(tax, Tax, money),
                ["cor"] = Pick(tax, CostOfRevenue, money), ["div"] = Pick(tax, Dividends, money), ["bb"] = Pick(tax, Buybacks, money), ["sh"] = Pick(tax, DilutedShares, "shares"),
            };

            // Años fiscales: los definen las fechas de cierre anuales de la ganancia neta (o de las ventas)
            var anchor = Annuals(series["ni"]).Count > 0 ? series["ni"] : series["rev"];
            foreach (var end in Annuals(anchor).Select(f => f.End).OrderByDescending(d => d).Take(6))
                r.Annual.Add(Period(series, end, annual: true));

            // Últimos 12 meses y los 12 meses un año antes
            var ttmEnd = LatestEnd(anchor);
            if (ttmEnd.HasValue)
            {
                r.Ttm = Period(series, ttmEnd.Value, annual: false);
                r.Ttm.Label = "Últimos 12 meses";
                r.TtmPrior = Period(series, ttmEnd.Value.AddYears(-1), annual: false);
                r.TtmPrior.Label = "12 meses anteriores";
                if (r.TtmPrior.Revenue == null && r.TtmPrior.NetIncome == null) r.TtmPrior = null;
            }

            // Balance más reciente y el de un año antes
            var debtFacts = (Pick(tax, DebtTotal, money), Pick(tax, DebtNonCurrent, money), Pick(tax, DebtCurrent, money), Pick(tax, ShortBorrow, money));
            var equityFacts = Pick(tax, Equity, money);
            var balEnd = equityFacts.Count > 0 ? equityFacts.Max(f => f.End) : (DateTime?)null;
            if (balEnd.HasValue)
            {
                var dei = facts.TryGetProperty("dei", out var d) && d.ValueKind == JsonValueKind.Object ? Pick(d, new[] { "EntityCommonStockSharesOutstanding" }, "shares") : new List<Fact>();
                var sharesOut = Pick(tax, SharesOut, "shares");
                BalanceFigures Bal(DateTime at, bool useDei) => new()
                {
                    End = at,
                    Equity = Instant(equityFacts, at),
                    Assets = Instant(Pick(tax, Assets, money), at),
                    CurrentAssets = Instant(Pick(tax, CurAssets, money), at),
                    CurrentLiabilities = Instant(Pick(tax, CurLiab, money), at),
                    Cash = Sum(Instant(Pick(tax, Cash, money), at), Instant(Pick(tax, StInvest, money), at)),
                    Debt = DebtAt(debtFacts, at),
                    SharesOutstanding = (useDei ? dei.OrderByDescending(f => f.End).FirstOrDefault()?.Val : null) ?? Instant(sharesOut, at),
                };
                r.Balance = Bal(balEnd.Value, true);
                var prior = equityFacts.Where(f => Math.Abs((f.End - balEnd.Value.AddYears(-1)).Days) <= 20).Select(f => f.End).FirstOrDefault();
                if (prior != default) r.BalancePrior = Bal(prior, false);
            }
            return r;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Moneda con el dato de ganancia neta o ventas más reciente, y la fecha de ese dato.</summary>
        private static (string currency, DateTime latest) DetectCurrency(JsonElement tax)
        {
            string best = "USD";
            DateTime bestEnd = DateTime.MinValue;
            foreach (var concept in NetIncome.Concat(Revenue))
            {
                if (!tax.TryGetProperty(concept, out var cpt) || cpt.ValueKind != JsonValueKind.Object ||
                    !cpt.TryGetProperty("units", out var units) || units.ValueKind != JsonValueKind.Object) continue;
                foreach (var u in units.EnumerateObject())
                {
                    if (u.Name.Contains('/') || u.Name is "shares" or "pure" || u.Value.ValueKind != JsonValueKind.Array) continue;
                    foreach (var e in u.Value.EnumerateArray())
                        if (TryDate(e, "end", out var end) && end > bestEnd) { bestEnd = end; best = u.Name; }
                }
            }
            return (best, bestEnd);
        }

        /// <summary>De la lista de conceptos, el que tenga el dato más reciente (ya sin duplicados).</summary>
        private static List<Fact> Pick(JsonElement tax, string[] concepts, string unit)
        {
            List<Fact>? best = null;
            DateTime bestEnd = DateTime.MinValue;
            foreach (var concept in concepts)
            {
                if (!tax.TryGetProperty(concept, out var cpt) || cpt.ValueKind != JsonValueKind.Object || !cpt.TryGetProperty("units", out var units)) continue;
                if (units.ValueKind != JsonValueKind.Object || !units.TryGetProperty(unit, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                var list = new List<Fact>();
                foreach (var e in arr.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    // Algunos datos vienen con valor nulo o no numérico: se saltean (antes rompían todo el análisis, caso NU)
                    if (!TryDate(e, "end", out var end) || !e.TryGetProperty("val", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var val)) continue;
                    var form = e.TryGetProperty("form", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() ?? "" : "";
                    // Solo informes contables. Los "proxy" (DEF 14A/14C) repiten cifras para la tabla de sueldos de directivos.
                    if (!IsFinancialForm(form)) continue;
                    DateTime? start = TryDate(e, "start", out var s) ? s : null;
                    TryDate(e, "filed", out var filed);
                    list.Add(new Fact(start, end, val, form, filed));
                }
                // Mismo período en varios informes: queda el último presentado (incluye correcciones)
                list = list.GroupBy(x => (x.Start, x.End)).Select(g => g.OrderByDescending(x => x.Filed).First()).ToList();
                if (list.Count == 0) continue;
                var maxEnd = list.Max(x => x.End);
                if (maxEnd > bestEnd.AddDays(5)) { best = list; bestEnd = maxEnd; }
            }
            return best ?? new List<Fact>();
        }

        private static bool IsFinancialForm(string form) =>
            form.StartsWith("10-K") || form.StartsWith("10-Q") || form.StartsWith("20-F") || form.StartsWith("40-F") || form.StartsWith("6-K");

        private static bool TryDate(JsonElement e, string name, out DateTime d)
        {
            d = default;
            return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String &&
                   DateTime.TryParseExact(p.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        private static List<Fact> Annuals(List<Fact> f) => f.Where(x => x.Days is >= 340 and <= 390).ToList();

        private static DateTime? LatestEnd(List<Fact> f)
        {
            var durations = f.Where(x => x.Days is >= 80 and <= 390).ToList();
            return durations.Count == 0 ? null : durations.Max(x => x.End);
        }

        private static PeriodFigures Period(Dictionary<string, List<Fact>> s, DateTime end, bool annual)
        {
            decimal? V(string k) => annual ? AnnualAt(s[k], end) : TtmAt(s[k], end);
            var p = new PeriodFigures
            {
                End = end,
                Label = annual ? end.Year.ToString() : "",
                Revenue = V("rev"), GrossProfit = V("gp"), OperatingIncome = V("op"), NetIncome = V("ni"),
                EpsDiluted = V("eps"), OperatingCashFlow = V("ocf"), Capex = V("capex"), DepreciationAmortization = V("da"),
                InterestExpense = V("int"), PretaxIncome = V("pre"), IncomeTax = V("tax"), DividendsPaid = V("div"), Buybacks = V("bb"),
            };
            if (p.GrossProfit == null && p.Revenue is > 0 && V("cor") is decimal cor && cor > 0 && cor < p.Revenue)
                p.GrossProfit = p.Revenue - cor;
            // Las acciones promedio no se suman: se toma el último dato del período
            p.DilutedShares = annual ? AnnualAt(s["sh"], end) : s["sh"].Where(x => x.End <= end.AddDays(20) && x.End >= end.AddDays(-120))
                .OrderByDescending(x => x.End).ThenByDescending(x => x.Days).FirstOrDefault()?.Val;
            return p;
        }

        private static decimal? AnnualAt(List<Fact> f, DateTime end) =>
            f.Where(x => x.Days is >= 340 and <= 390 && Math.Abs((x.End - end).Days) <= 20)
             .OrderByDescending(x => x.Filed).FirstOrDefault()?.Val;

        /// <summary>Últimos 12 meses terminando cerca de "end".</summary>
        private static decimal? TtmAt(List<Fact> f, DateTime end)
        {
            var annual = f.Where(x => x.Days is >= 340 and <= 390 && x.End <= end.AddDays(20))
                          .OrderByDescending(x => x.End).FirstOrDefault();
            if (annual == null) return null;
            if (Math.Abs((annual.End - end).Days) <= 20) return annual.Val;

            // Acumulado del año en curso que termina en "end" (el más largo: 3, 6 o 9 meses)
            var ytd = f.Where(x => x.Days is >= 80 and <= 300 && Math.Abs((x.End - end).Days) <= 20 && x.Start >= annual.End.AddDays(-5))
                       .OrderByDescending(x => x.Days).FirstOrDefault();
            if (ytd == null) return null;
            var prior = f.Where(x => Math.Abs((x.End - ytd.End.AddYears(-1)).Days) <= 20 && Math.Abs(x.Days - ytd.Days) <= 20)
                         .OrderByDescending(x => x.Filed).FirstOrDefault();
            if (prior == null) return null;
            return annual.Val + ytd.Val - prior.Val;
        }

        private static decimal? Instant(List<Fact> f, DateTime at) =>
            f.Where(x => x.Start == null && Math.Abs((x.End - at).Days) <= 5).OrderByDescending(x => x.Filed).FirstOrDefault()?.Val;

        private static decimal? DebtAt((List<Fact> total, List<Fact> nonCur, List<Fact> cur, List<Fact> shortB) d, DateTime at)
        {
            var total = Instant(d.total, at) ?? Sum(Instant(d.nonCur, at), Instant(d.cur, at));
            return Sum(total, Instant(d.shortB, at));
        }

        private static decimal? Sum(decimal? a, decimal? b) => a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;
    }
}
