namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Empresas de EE.UU. con CEDEAR en BYMA que entran en el ranking fundamental, agrupadas en sectores amplios.
    /// Solo emisoras locales de EE.UU. (presentan 10-K en dólares), así los números son comparables entre sí.
    /// </summary>
    public static class ScreenerUniverse
    {
        public record Entry(string Symbol, string Name, string Sector, string Group);

        public static readonly string[] Sectors = { "Tecnología", "Finanzas", "Salud", "Consumo", "Industria", "Energía y materiales" };

        private static Entry T(string s, string n, string g = "Tecnología") => new(s, n, "Tecnología", g);
        private static Entry F(string s, string n, string g = "Finanzas") => new(s, n, "Finanzas", g);
        private static Entry H(string s, string n) => new(s, n, "Salud", "Salud");
        private static Entry C(string s, string n, string g = "Consumo") => new(s, n, "Consumo", g);
        private static Entry I(string s, string n) => new(s, n, "Industria", "Industria");
        private static Entry E(string s, string n, string g = "Energía") => new(s, n, "Energía y materiales", g);

        public static readonly IReadOnlyList<Entry> All = new List<Entry>
        {
            T("AAPL", "Apple"), T("MSFT", "Microsoft"), T("GOOGL", "Alphabet (Google)"), T("META", "Meta"), T("AMZN", "Amazon"),
            T("NVDA", "NVIDIA", "Semiconductores"), T("AVGO", "Broadcom", "Semiconductores"), T("AMD", "AMD", "Semiconductores"),
            T("QCOM", "Qualcomm", "Semiconductores"), T("TXN", "Texas Instruments", "Semiconductores"), T("MU", "Micron", "Semiconductores"),
            T("AMAT", "Applied Materials", "Semiconductores"), T("INTC", "Intel", "Semiconductores"),
            T("ORCL", "Oracle"), T("IBM", "IBM"), T("CSCO", "Cisco"), T("CRM", "Salesforce", "Software"), T("ADBE", "Adobe", "Software"),
            T("NOW", "ServiceNow", "Software"), T("PLTR", "Palantir", "Software"), T("NFLX", "Netflix"), T("UBER", "Uber"),

            F("JPM", "JPMorgan"), F("BAC", "Bank of America"), F("WFC", "Wells Fargo"), F("C", "Citigroup"), F("GS", "Goldman Sachs"),
            F("MS", "Morgan Stanley"), F("BLK", "BlackRock"), F("BRKB", "Berkshire Hathaway"), F("AXP", "American Express"),
            F("V", "Visa", "Pagos y e-commerce"), F("MA", "Mastercard", "Pagos y e-commerce"), F("PYPL", "PayPal", "Pagos y e-commerce"),
            F("MELI", "MercadoLibre", "Pagos y e-commerce"),

            H("LLY", "Eli Lilly"), H("JNJ", "Johnson & Johnson"), H("UNH", "UnitedHealth"), H("ABBV", "AbbVie"), H("MRK", "Merck"),
            H("PFE", "Pfizer"), H("ABT", "Abbott"), H("AMGN", "Amgen"), H("BMY", "Bristol-Myers Squibb"), H("GILD", "Gilead"),
            H("MDT", "Medtronic"), H("CVS", "CVS Health"),

            C("WMT", "Walmart"), C("COST", "Costco"), C("KO", "Coca-Cola"), C("PEP", "PepsiCo"), C("PG", "Procter & Gamble"),
            C("MCD", "McDonald's"), C("SBUX", "Starbucks"), C("NKE", "Nike"), C("HD", "Home Depot"), C("TGT", "Target"),
            C("PM", "Philip Morris"), C("MO", "Altria"), C("CL", "Colgate-Palmolive"), C("DIS", "Disney"), C("TSLA", "Tesla", "Automotriz"),

            I("CAT", "Caterpillar"), I("DE", "Deere"), I("GE", "GE Aerospace"), I("HON", "Honeywell"), I("LMT", "Lockheed Martin"),
            I("RTX", "RTX"), I("BA", "Boeing"), I("MMM", "3M"), I("UPS", "UPS"),

            E("XOM", "Exxon Mobil"), E("CVX", "Chevron"), E("COP", "ConocoPhillips"), E("OXY", "Occidental"), E("SLB", "SLB (Schlumberger)"),
            E("HAL", "Halliburton"), E("NEM", "Newmont", "Materiales"), E("FCX", "Freeport-McMoRan", "Materiales"),
        };

        private static readonly Dictionary<string, Entry> BySymbol = All.ToDictionary(e => e.Symbol, StringComparer.OrdinalIgnoreCase);

        public static Entry? Find(string symbol) => BySymbol.TryGetValue(symbol, out var e) ? e : null;

        /// <summary>Activo analizable para el motor fundamental (usa el del catálogo si existe, por relaciones como BRKB).</summary>
        public static Asset ToAsset(Entry e)
        {
            var a = AssetCatalog.Resolve(e.Symbol);
            return a with { Name = e.Name };
        }

        /// <summary>Sector amplio de cualquier activo (para el diagnóstico del portafolio).</summary>
        public static string BroadSector(string symbol, string? iolTipo)
        {
            var s = symbol.ToUpperInvariant();
            if (Find(s) is { } e) return e.Sector;
            if (ArgSectors.TryGetValue(s, out var arg)) return arg;
            var a = AssetCatalog.Resolve(s);
            if (a.IsCrypto || s is "IBIT" or "ETHA" or "BITF" or "MSTR") return "Cripto";
            if (s is "GLD" or "IAU" or "SLV") return "Oro y metales";
            if (a.IsEtf) return s is "XLV" ? "Salud" : s is "XLF" ? "Finanzas" : s is "XLE" ? "Energía y materiales" : s is "XLP" ? "Consumo" : s is "SOXX" ? "Tecnología" : "ETF de índice";
            return a.Group switch
            {
                "Tecnología" or "Software" or "Semiconductores" => "Tecnología",
                "Pagos y e-commerce" or "Finanzas" => "Finanzas",
                "Salud" => "Salud",
                "Consumo" or "Automotriz" => "Consumo",
                "Industria" => "Industria",
                "Energía" => "Energía y materiales",
                _ => "Otros",
            };
        }

        private static readonly Dictionary<string, string> ArgSectors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["GGAL"] = "Finanzas", ["BMA"] = "Finanzas", ["SUPV"] = "Finanzas", ["BBAR"] = "Finanzas", ["BYMA"] = "Finanzas", ["VALO"] = "Finanzas",
            ["YPFD"] = "Energía y materiales", ["PAMP"] = "Energía y materiales", ["VIST"] = "Energía y materiales", ["CEPU"] = "Energía y materiales",
            ["EDN"] = "Energía y materiales", ["TGSU2"] = "Energía y materiales", ["TGNO4"] = "Energía y materiales", ["TRAN"] = "Energía y materiales",
            ["METR"] = "Energía y materiales", ["ALUA"] = "Energía y materiales", ["TXAR"] = "Energía y materiales", ["LOMA"] = "Energía y materiales",
            ["TECO2"] = "Tecnología", ["IRSA"] = "Otros", ["CRES"] = "Consumo", ["COME"] = "Industria", ["MIRG"] = "Industria",
        };
    }
}
