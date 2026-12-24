namespace InvertirOnlineApp.Models
{
    /// <summary>Un pilar del puntaje (0 a 100) con su peso y por qué tiene ese valor.</summary>
    public class Pillar
    {
        public string Name { get; set; } = "";
        public int? Score { get; set; }
        public decimal Weight { get; set; }
        public string Summary { get; set; } = "";
    }

    /// <summary>Resultado del análisis técnico de un activo.</summary>
    public class TechnicalReport
    {
        public string Symbol { get; set; } = "";
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
        public string Currency { get; set; } = "USD";
        public string DataSymbol { get; set; } = "";
        public DateTime? LastBar { get; set; }
        public DateTime? AsOfUtc { get; set; }
        public bool Stale { get; set; }
        public string? Error { get; set; }

        // Precio y retornos
        public decimal? Price { get; set; }
        public decimal? ChangeDay { get; set; }
        public decimal? Return1M { get; set; }
        public decimal? Return3M { get; set; }
        public decimal? Return6M { get; set; }
        public decimal? Return1Y { get; set; }
        public decimal? High52 { get; set; }
        public decimal? Low52 { get; set; }
        public decimal? FromHigh52 { get; set; }

        // Tendencia
        public decimal? Sma20 { get; set; }
        public decimal? Sma50 { get; set; }
        public decimal? Sma200 { get; set; }
        public decimal? Ema20 { get; set; }
        public decimal? DistSma50 { get; set; }
        public decimal? DistSma200 { get; set; }
        public bool? Sma200Rising { get; set; }
        public int? BarsSinceCross { get; set; }
        public bool? GoldenCross { get; set; }
        public decimal? Adx { get; set; }
        public decimal? PlusDi { get; set; }
        public decimal? MinusDi { get; set; }

        // Momentum
        public decimal? Rsi { get; set; }
        public decimal? Macd { get; set; }
        public decimal? MacdSignal { get; set; }
        public decimal? MacdHist { get; set; }
        public bool? MacdHistRising { get; set; }

        // Volatilidad / riesgo
        public decimal? BollUpper { get; set; }
        public decimal? BollLower { get; set; }
        public decimal? PercentB { get; set; }
        public decimal? Atr { get; set; }
        public decimal? AtrPct { get; set; }
        public decimal? VolatilityAnnual { get; set; }
        public decimal? MaxDrawdown1Y { get; set; }

        // Volumen
        public decimal? RelativeVolume { get; set; }
        public decimal? UpDownVolume { get; set; }

        // Fuerza relativa vs S&P 500 (puntos porcentuales)
        public decimal? RelStrength3M { get; set; }
        public decimal? RelStrength6M { get; set; }

        // Niveles y gestión del riesgo
        public List<decimal> Supports { get; set; } = new();
        public List<decimal> Resistances { get; set; } = new();
        public decimal? StopLoss { get; set; }
        public decimal? RiskToStopPct { get; set; }
        public decimal? Target { get; set; }
        public decimal? RewardRisk { get; set; }

        // Conclusión
        public List<Pillar> Pillars { get; set; } = new();
        public int Score { get; set; }
        public string Setup { get; set; } = "";
        public string Signal { get; set; } = "";
        public string SignalTone { get; set; } = "neutral";
        public bool Overextended { get; set; }
        public List<string> Positives { get; set; } = new();
        public List<string> Negatives { get; set; } = new();

        /// <summary>Series para el gráfico (solo en la ficha individual).</summary>
        public ChartSeries? Chart { get; set; }
    }

    public class ChartSeries
    {
        public List<string> Dates { get; set; } = new();
        public List<decimal> Open { get; set; } = new();
        public List<decimal> High { get; set; } = new();
        public List<decimal> Low { get; set; } = new();
        public List<decimal> Close { get; set; } = new();
        public List<decimal> Volume { get; set; } = new();
        public List<decimal?> Sma50 { get; set; } = new();
        public List<decimal?> Sma200 { get; set; } = new();
        public List<decimal?> BollUpper { get; set; } = new();
        public List<decimal?> BollLower { get; set; } = new();
        public List<decimal?> Rsi { get; set; } = new();
        public List<decimal?> Macd { get; set; } = new();
        public List<decimal?> MacdSignal { get; set; } = new();
        public List<decimal?> MacdHist { get; set; } = new();
    }
}
