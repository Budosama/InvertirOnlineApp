namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// De dónde salen las velas de un activo.
    /// </summary>
    public enum PriceSource { TwelveData, Iol }

    /// <summary>
    /// Un activo analizable. "Symbol" es como lo escribe el usuario o IOL (p. ej. BRKB, YPFD);
    /// TwelveDataSymbol / AlphaVantageSymbol son los tickers del subyacente en EE.UU.
    /// </summary>
    public record Asset(
        string Symbol,
        string Name,
        string Group,
        string? TwelveDataSymbol,
        string? AlphaVantageSymbol,
        PriceSource Source = PriceSource.TwelveData,
        bool IsEtf = false,
        bool IsCrypto = false,
        decimal? SharesPerUnit = 1,
        bool RatioVerified = false)
    {
        /// <summary>Ticker en EE.UU. para balances (SEC) y datos de analistas (Alpha Vantage).</summary>
        public string? UsTicker => AlphaVantageSymbol;
        public bool HasFundamentals => !IsEtf && !IsCrypto && AlphaVantageSymbol != null;
        public string Currency => Source == PriceSource.Iol ? "ARS" : "USD";
    }

    /// <summary>
    /// Catálogo único para análisis técnico y fundamental (antes estaba copiado en 4 lugares).
    /// También traduce los símbolos de IOL (CEDEARs y acciones locales) al ticker de EE.UU.
    /// </summary>
    public static class AssetCatalog
    {
        private static Asset S(string s, string name, string group, string? us = null) =>
            new(s, name, group, us ?? s, (us ?? s).Replace('.', '-'), SharesPerUnit: group.StartsWith("Argentina") ? null : 1);

        /// <summary>ADR o clase de acción con relación conocida (acciones reportadas por unidad que cotiza).</summary>
        private static Asset R(string s, string name, string group, string us, decimal sharesPerUnit) =>
            new(s, name, group, us, us.Replace('.', '-'), SharesPerUnit: sharesPerUnit, RatioVerified: true);

        private static Asset E(string s, string name) => new(s, name, "ETF", s, null, IsEtf: true);

        private static Asset C(string s, string name) => new(s + "/USD", name, "Cripto", s + "/USD", null, IsCrypto: true);

        /// <summary>Acción que solo cotiza en BYMA: se analiza con la serie histórica de IOL, en pesos.</summary>
        private static Asset L(string s, string name) => new(s, name, "Argentina (BYMA)", null, null, PriceSource.Iol);

        public static readonly IReadOnlyList<Asset> All = new List<Asset>
        {
            S("AAPL", "Apple", "Tecnología"), S("MSFT", "Microsoft", "Tecnología"), S("GOOGL", "Alphabet (Google)", "Tecnología"),
            S("AMZN", "Amazon", "Tecnología"), S("META", "Meta", "Tecnología"), S("NVDA", "NVIDIA", "Semiconductores"),
            S("AMD", "AMD", "Semiconductores"), S("TSM", "TSMC", "Semiconductores"), S("ASML", "ASML", "Semiconductores"),
            S("AVGO", "Broadcom", "Semiconductores"), S("INTC", "Intel", "Semiconductores"), S("ORCL", "Oracle", "Tecnología"),
            S("IBM", "IBM", "Tecnología"), S("CRM", "Salesforce", "Software"), S("ADBE", "Adobe", "Software"),
            S("PLTR", "Palantir", "Software"), S("SNOW", "Snowflake", "Software"), S("CRWD", "CrowdStrike", "Software"),
            S("PANW", "Palo Alto Networks", "Software"), S("NET", "Cloudflare", "Software"), S("DDOG", "Datadog", "Software"),
            R("SHOP", "Shopify", "Software", "SHOP", 1),
            S("MELI", "MercadoLibre", "Pagos y e-commerce"), R("NU", "Nu Holdings", "Pagos y e-commerce", "NU", 1),
            S("V", "Visa", "Pagos y e-commerce"), S("MA", "Mastercard", "Pagos y e-commerce"), S("PYPL", "PayPal", "Pagos y e-commerce"),
            S("XYZ", "Block (ex Square)", "Pagos y e-commerce"), S("COIN", "Coinbase", "Pagos y e-commerce"),
            S("COST", "Costco", "Consumo"), S("WMT", "Walmart", "Consumo"), S("KO", "Coca-Cola", "Consumo"),
            S("PEP", "PepsiCo", "Consumo"), S("MCD", "McDonald's", "Consumo"), S("SBUX", "Starbucks", "Consumo"),
            S("NKE", "Nike", "Consumo"), S("PG", "Procter & Gamble", "Consumo"), S("HD", "Home Depot", "Consumo"),
            R("BRKB", "Berkshire Hathaway", "Finanzas", "BRK.B", 1m / 1500), S("JPM", "JPMorgan", "Finanzas"),
            S("BAC", "Bank of America", "Finanzas"), S("GS", "Goldman Sachs", "Finanzas"), S("MS", "Morgan Stanley", "Finanzas"),
            S("JNJ", "Johnson & Johnson", "Salud"), S("LLY", "Eli Lilly", "Salud"), S("UNH", "UnitedHealth", "Salud"),
            S("ABBV", "AbbVie", "Salud"), S("PFE", "Pfizer", "Salud"),
            S("CAT", "Caterpillar", "Industria"), S("GE", "GE Aerospace", "Industria"), S("RTX", "RTX", "Industria"),
            S("BA", "Boeing", "Industria"),
            S("XOM", "Exxon Mobil", "Energía"), S("CVX", "Chevron", "Energía"), S("COP", "ConocoPhillips", "Energía"),
            S("SLB", "SLB (Schlumberger)", "Energía"), R("VIST", "Vista Energy", "Energía", "VIST", 1),
            S("TSLA", "Tesla", "Automotriz"), S("RIVN", "Rivian", "Automotriz"),
            // Argentinas con ADR en EE.UU. (se analizan en dólares, sin ruido del CCL)
            R("YPFD", "YPF", "Argentina (ADR)", "YPF", 1), R("PAMP", "Pampa Energía", "Argentina (ADR)", "PAM", 25),
            S("GGAL", "Grupo Galicia", "Argentina (ADR)"), S("BMA", "Banco Macro", "Argentina (ADR)"),
            S("SUPV", "Supervielle", "Argentina (ADR)"), S("BBAR", "BBVA Argentina", "Argentina (ADR)"),
            S("EDN", "Edenor", "Argentina (ADR)"), S("CEPU", "Central Puerto", "Argentina (ADR)"),
            S("TGSU2", "Transportadora Gas del Sur", "Argentina (ADR)", "TGS"), S("TECO2", "Telecom Argentina", "Argentina (ADR)", "TEO"),
            S("LOMA", "Loma Negra", "Argentina (ADR)"), S("IRSA", "IRSA", "Argentina (ADR)", "IRS"),
            S("CRES", "Cresud", "Argentina (ADR)", "CRESY"),
            // Solo BYMA
            L("BYMA", "Bolsas y Mercados Argentinos"), L("ALUA", "Aluar"), L("TXAR", "Ternium Argentina"),
            L("COME", "Sociedad Comercial del Plata"), L("MIRG", "Mirgor"), L("TRAN", "Transener"), L("METR", "Metrogas"),
            E("SPY", "S&P 500"), E("QQQ", "Nasdaq 100"), E("DIA", "Dow Jones"), E("IWM", "Russell 2000"),
            E("VTI", "Mercado total EE.UU."), E("EEM", "Mercados emergentes"), E("EFA", "Desarrollados ex EE.UU."),
            E("EWZ", "Brasil"), E("ILF", "Latinoamérica 40"), E("XLV", "Salud (sector)"), E("XLP", "Consumo básico (sector)"),
            E("XLF", "Financiero (sector)"), E("XLE", "Energía (sector)"), E("SOXX", "Semiconductores (sector)"),
            E("ARKK", "ARK Innovation"), E("GLD", "Oro"), E("IBIT", "Bitcoin (iShares)"),
            C("BTC", "Bitcoin"), C("ETH", "Ethereum"), C("SOL", "Solana"), C("XRP", "XRP"), C("ADA", "Cardano"),
            C("DOGE", "Dogecoin"), C("AVAX", "Avalanche"), C("LINK", "Chainlink"),
        };

        /// <summary>Más ETFs con CEDEAR en BYMA. No se listan en los grupos para no gastar cupo de precios.</summary>
        private static readonly Dictionary<string, string> OtrosEtfs = new(StringComparer.OrdinalIgnoreCase)
        {
            ["GDX"] = "Mineras de oro (VanEck)", ["GDXJ"] = "Mineras de oro chicas (VanEck)", ["SLV"] = "Plata", ["IAU"] = "Oro (iShares)",
            ["VOO"] = "S&P 500 (Vanguard)", ["IVV"] = "S&P 500 (iShares)", ["VEA"] = "Desarrollados (Vanguard)", ["VWO"] = "Emergentes (Vanguard)",
            ["IEMG"] = "Emergentes (iShares Core)", ["EWJ"] = "Japón", ["FXI"] = "China grandes empresas", ["KWEB"] = "Internet China",
            ["INDA"] = "India", ["ARGT"] = "Argentina (Global X)", ["XLK"] = "Tecnología (sector)", ["XLI"] = "Industria (sector)",
            ["XLY"] = "Consumo discrecional (sector)", ["XLU"] = "Servicios públicos (sector)", ["XLB"] = "Materiales (sector)",
            ["XLC"] = "Comunicaciones (sector)", ["SMH"] = "Semiconductores (VanEck)", ["URA"] = "Uranio", ["TLT"] = "Bonos del Tesoro de EE.UU. 20+ años",
            ["HYG"] = "Bonos corporativos de alto rendimiento", ["VNQ"] = "Inmobiliario EE.UU.", ["USO"] = "Petróleo", ["ETHA"] = "Ethereum (iShares)",
            ["BITO"] = "Bitcoin futuros (ProShares)", ["ACWI"] = "Acciones globales", ["EWW"] = "México", ["ITA"] = "Aeroespacial y defensa",
        };

        private static readonly Dictionary<string, Asset> BySymbol =
            All.ToDictionary(a => a.Symbol, StringComparer.OrdinalIgnoreCase);

        /// <summary>CEDEARs cuyo ticker en BYMA difiere del de EE.UU.</summary>
        private static readonly Dictionary<string, string> CedearAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DISN"] = "DIS", ["BA.C"] = "BAC", ["BRK.B"] = "BRKB", ["BRK-B"] = "BRKB", ["SQ"] = "XYZ",
            ["YPF"] = "YPFD", ["PAM"] = "PAMP", ["TGS"] = "TGSU2", ["TEO"] = "TECO2", ["IRS"] = "IRSA", ["CRESY"] = "CRES",
        };

        public static IEnumerable<string> Groups => All.Select(a => a.Group).Distinct();

        /// <summary>Busca un activo por símbolo. Si no está en el catálogo, asume una acción de EE.UU.</summary>
        public static Asset Resolve(string symbol)
        {
            symbol = symbol.Trim().ToUpperInvariant();
            if (BySymbol.TryGetValue(symbol, out var a)) return a;
            if (CedearAliases.TryGetValue(symbol, out var alias))
            {
                if (BySymbol.TryGetValue(alias, out a)) return a;
                // CEDEAR con ticker propio en BYMA (p. ej. DISN): se analiza el ticker de EE.UU.
                return new Asset(symbol, alias, "Otros", alias, alias.Replace('.', '-'));
            }
            if (BySymbol.TryGetValue(symbol + "/USD", out a)) return a;
            if (symbol.Contains('/')) return new Asset(symbol, symbol, "Cripto", symbol, null, IsCrypto: true);
            // ETFs con CEDEAR que no están en los grupos: se reconocen como fondos (sin balances propios)
            if (OtrosEtfs.TryGetValue(symbol, out var etfName)) return E(symbol.ToUpperInvariant(), etfName);
            // Empresas del ranking que no están en el catálogo: mismo nombre y sector que en el ranking
            if (ScreenerUniverse.Find(symbol) is { } e) return new Asset(symbol, e.Name, e.Group, symbol, symbol.Replace('.', '-'));
            return new Asset(symbol, symbol, "Otros", symbol, symbol.Replace('.', '-'));
        }

        /// <summary>
        /// Convierte una tenencia de IOL en un activo analizable. Devuelve null para bonos,
        /// letras, ONs, FCIs y cauciones (no tienen sentido para este análisis).
        /// </summary>
        public static Asset? FromIol(string simbolo, string? tipo)
        {
            var t = (tipo ?? "").ToLowerInvariant();
            bool cedear = t.Contains("cedear");
            bool accion = t.Contains("accion");
            if (!cedear && !accion) return null;
            var a = Resolve(simbolo);
            if (accion && a.Group == "Otros")
                return new Asset(simbolo.ToUpperInvariant(), simbolo.ToUpperInvariant(), "Argentina (BYMA)", null, null, PriceSource.Iol);
            return a;
        }
    }
}
