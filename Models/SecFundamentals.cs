namespace InvertirOnlineApp.Models
{
    /// <summary>Cifras de un período (año fiscal o últimos 12 meses), en la moneda en que reporta la empresa.</summary>
    public class PeriodFigures
    {
        public string Label { get; set; } = "";
        public DateTime End { get; set; }
        public decimal? Revenue { get; set; }
        public decimal? GrossProfit { get; set; }
        public decimal? OperatingIncome { get; set; }
        public decimal? NetIncome { get; set; }
        public decimal? EpsDiluted { get; set; }
        public decimal? OperatingCashFlow { get; set; }
        public decimal? Capex { get; set; }
        public decimal? DepreciationAmortization { get; set; }
        public decimal? InterestExpense { get; set; }
        public decimal? PretaxIncome { get; set; }
        public decimal? IncomeTax { get; set; }
        public decimal? DividendsPaid { get; set; }
        public decimal? Buybacks { get; set; }
        public decimal? DilutedShares { get; set; }

        public decimal? FreeCashFlow => OperatingCashFlow.HasValue ? OperatingCashFlow - Math.Abs(Capex ?? 0) : null;
        public decimal? Ebitda => OperatingIncome.HasValue && DepreciationAmortization.HasValue ? OperatingIncome + DepreciationAmortization : null;
    }

    /// <summary>Balance a una fecha.</summary>
    public class BalanceFigures
    {
        public DateTime End { get; set; }
        public decimal? Equity { get; set; }
        public decimal? Assets { get; set; }
        public decimal? CurrentAssets { get; set; }
        public decimal? CurrentLiabilities { get; set; }
        public decimal? Cash { get; set; }
        public decimal? Debt { get; set; }
        public decimal? SharesOutstanding { get; set; }
    }

    /// <summary>
    /// Estados contables normalizados a partir de los datos XBRL que las empresas presentan a la SEC.
    /// Sirve igual para empresas de EE.UU. (US GAAP, 10-K/10-Q) y extranjeras (IFRS, 20-F).
    /// </summary>
    public class SecFundamentals
    {
        public string Ticker { get; set; } = "";
        public int Cik { get; set; }
        public string Name { get; set; } = "";
        public string Currency { get; set; } = "USD";
        public bool ForeignFiler { get; set; }
        public string Taxonomy { get; set; } = "us-gaap";
        public DateTime? LastFiled { get; set; }
        public string? LastForm { get; set; }

        /// <summary>Últimos 12 meses (año fiscal + acumulado del año en curso − acumulado del año anterior).</summary>
        public PeriodFigures? Ttm { get; set; }

        /// <summary>Los 12 meses que terminan un año antes de <see cref="Ttm"/> (para crecimiento interanual).</summary>
        public PeriodFigures? TtmPrior { get; set; }

        /// <summary>Años fiscales, del más reciente al más viejo (hasta 6).</summary>
        public List<PeriodFigures> Annual { get; set; } = new();

        public BalanceFigures? Balance { get; set; }
        public BalanceFigures? BalancePrior { get; set; }
    }
}
