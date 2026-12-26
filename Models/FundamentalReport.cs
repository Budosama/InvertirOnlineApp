namespace InvertirOnlineApp.Models
{
    public class FairValueMethod
    {
        public string Name { get; set; } = "";
        public decimal Value { get; set; }
        public string Note { get; set; } = "";
    }

    public class FinancialYear
    {
        public string Year { get; set; } = "";
        public decimal? Revenue { get; set; }
        public decimal? NetIncome { get; set; }
        public decimal? FreeCashFlow { get; set; }
        public decimal? OperatingMargin { get; set; }
    }

    /// <summary>Resultado del análisis fundamental de una empresa.</summary>
    public class FundamentalReport
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
        public string Sector { get; set; } = "";
        public string Industry { get; set; } = "";
        public string? Description { get; set; }
        public string Currency { get; set; } = "USD";
        public DateTime? AsOfUtc { get; set; }
        public bool Stale { get; set; }
        public bool HasStatements { get; set; }
        public string? Error { get; set; }
        public string? Notice { get; set; }
        public string Source { get; set; } = "";
        public string PeriodLabel { get; set; } = "";
        public DateTime? LastFiled { get; set; }
        public string? LastForm { get; set; }
        public bool ValuationReliable { get; set; }

        public decimal? Price { get; set; }
        public decimal? MarketCap { get; set; }
        public decimal? Beta { get; set; }
        public decimal? High52 { get; set; }
        public decimal? Low52 { get; set; }

        // Valuación
        public decimal? TrailingPE { get; set; }
        public decimal? ForwardPE { get; set; }
        public decimal? Peg { get; set; }
        public decimal? PriceToSales { get; set; }
        public decimal? PriceToBook { get; set; }
        public decimal? EvToEbitda { get; set; }
        public decimal? FcfYield { get; set; }
        public decimal? SectorPE { get; set; }
        public decimal? SectorEvEbitda { get; set; }

        // Calidad
        public decimal? Roe { get; set; }
        public decimal? Roa { get; set; }
        public decimal? Roic { get; set; }
        public decimal? GrossMargin { get; set; }
        public decimal? OperatingMargin { get; set; }
        public decimal? NetMargin { get; set; }
        public decimal? FcfMargin { get; set; }

        // Crecimiento (%): últimos 12 meses contra los 12 anteriores
        public decimal? RevenueGrowth { get; set; }
        public decimal? EpsGrowth { get; set; }
        public decimal? RevenueCagr3Y { get; set; }
        public decimal? NetIncomeCagr3Y { get; set; }

        // Salud financiera
        public decimal? DebtToEquity { get; set; }
        public decimal? NetDebtToEbitda { get; set; }
        public decimal? CurrentRatio { get; set; }
        public decimal? InterestCoverage { get; set; }
        public bool NetCash { get; set; }

        // Accionista
        public decimal? DividendYield { get; set; }
        public decimal? PayoutRatio { get; set; }
        public decimal? ShareCountChange { get; set; }

        // Analistas
        public decimal? AnalystTarget { get; set; }
        public int AnalystCount { get; set; }
        public decimal? AnalystBullishPct { get; set; }

        public List<FinancialYear> History { get; set; } = new();

        // Valor razonable
        public List<FairValueMethod> FairValueMethods { get; set; } = new();
        public decimal? FairValue { get; set; }
        public decimal? Upside { get; set; }
        public bool FairValueUncertain { get; set; }
        public List<string> FairValueNotes { get; set; } = new();
        public decimal? NetIncomeTtm { get; set; }
        public string ValuationLabel { get; set; } = "";

        // Conclusión
        public List<Pillar> Pillars { get; set; } = new();
        public int Score { get; set; }
        public int Confidence { get; set; }
        public string Verdict { get; set; } = "";
        public string VerdictTone { get; set; } = "neutral";
        public List<string> Positives { get; set; } = new();
        public List<string> Negatives { get; set; } = new();
    }

    /// <summary>Tenencia del usuario en IOL, para contextualizar la decisión.</summary>
    public class Holding
    {
        public decimal Cantidad { get; set; }
        public decimal Ppc { get; set; }
        public decimal GananciaPct { get; set; }
        public decimal Valorizado { get; set; }
        public decimal PesoPct { get; set; }
    }

    /// <summary>Veredicto que combina fundamentals (qué comprar) con técnico (cuándo).</summary>
    public class Decision
    {
        public string Action { get; set; } = "";
        public string Tone { get; set; } = "neutral";
        public string Headline { get; set; } = "";
        public List<string> Reasons { get; set; } = new();
        public string? IfHolding { get; set; }
    }
}
