using System.Globalization;
using System.Text.RegularExpressions;
using InvertirOnlineApp.Services.Data;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Análisis automático de titulares por palabras clave (inglés y castellano): tono (positivo/negativo)
    /// y temas (resultados, analistas, juicios...). Más los avisos oficiales ante la SEC traducidos a castellano.
    /// No lee la nota completa: sirve para ordenar qué mirar primero, no para reemplazar la lectura.
    /// </summary>
    public static class NewsAnalyzer
    {
        private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

        public class Headline
        {
            public string Title { get; set; } = "";
            public string Source { get; set; } = "";
            public string Url { get; set; } = "";
            public DateTime PublishedUtc { get; set; }
            public int Score { get; set; }
            public string Tone => Score > 0 ? "pos" : Score < 0 ? "neg" : "neu";
            public List<string> Tags { get; set; } = new();
        }

        public class FilingView
        {
            public DateTime Fecha { get; set; }
            public string Form { get; set; } = "";
            public string Texto { get; set; } = "";
            public bool Atencion { get; set; }
            public string Url { get; set; } = "";
        }

        public class Result
        {
            public List<Headline> Headlines { get; set; } = new();
            public List<FilingView> Filings { get; set; } = new();
            public int Positivas { get; set; }
            public int Negativas { get; set; }
            public string Tone { get; set; } = "neu";      // pos | neg | mix | neu
            public string Label { get; set; } = "";
            public string Summary { get; set; } = "";
            public List<string> Topics { get; set; } = new();
            public bool Atencion { get; set; }
        }

        // ---- Léxico (palabra o frase, peso) ----
        private static readonly (Regex Re, int W)[] Lexicon = Build(new (string, int)[]
        {
            // inglés positivo
            (@"beats?|tops (estimates|expectations|forecasts)|exceeds?|surpass(es|ed)?", 2), (@"soar(s|ed|ing)?|skyrocket(s|ed)?|surg(e|es|ed|ing)", 2), (@"record (high|revenue|profit|sales)", 2),
            (@"jump(s|ed)?|rall(y|ies|ied)|climb(s|ed)?|gain(s|ed)?|rise(s)?|rose|rebound(s|ed)?", 1), (@"upgrade(s|d)?|outperform|overweight|buy rating|raises? (\w+ )?(price )?target", 2),
            (@"raises? (guidance|forecast|outlook|dividend)|boost(s|ed)? (guidance|dividend|outlook)", 2), (@"buyback|repurchase", 1), (@"approv(al|ed|es)|wins?|won|secures?", 1),
            (@"partnership|deal with|contract", 1), (@"strong (demand|results|growth|quarter)|profit (rises|jumps|grows)|growth accelerates", 1), (@"breakthrough|expands?|expansion", 1),
            // inglés negativo
            (@"miss(es|ed)?|falls? short", -2), (@"plung(e|es|ed|ing)|plummet(s|ed)?|crash(es|ed)?|tumbl(e|es|ed)|sink(s)?|sank", -2), (@"fall(s|ing)?|fell|drop(s|ped)?|slid(e|es)?|slip(s|ped)?|declin(e|es|ed)|slump(s|ed)?|lower(s|ed)?", -1),
            (@"downgrade(s|d)?|underperform|underweight|sell rating|cuts? (\w+ )?(price )?target", -2), (@"cuts? (guidance|forecast|outlook|dividend)|lowers? (guidance|forecast|outlook)|warns?|warning", -2),
            (@"lawsuit|sues|sued|probe|investigation|antitrust|fined?|penalt(y|ies)|charged", -1), (@"recall(s|ed)?|layoffs?|job cuts|halt(s|ed)?|delay(s|ed)?|bankruptcy|default(s|ed)?", -1),
            (@"weak (demand|results|quarter|sales)|loss(es)?|loss widens", -1), (@"tariffs? (hit|threat)|ban(s|ned)?", -1),
            // castellano positivo
            (@"sub(e|en|ió|ieron)|dispar(a|an|ó)|vuela(n)?|rebot(a|an|ó)|avanz(a|an|ó)|repunt(a|an|ó)", 1), (@"récord|máximo histórico", 2), (@"super(a|ó|aron) (las )?expectativas|mejor de lo esperado", 2),
            (@"mejora(n)? (la )?(calificación|recomendación)|eleva(n)? (el )?precio objetivo", 2), (@"recompra|dividendo extraordinario|aumenta(n)? (el )?dividendo", 1), (@"aprueba|aprobó|acuerdo|inversión|expansión|crece(n)?|creció", 1),
            // castellano negativo
            (@"ca(e|en|yó|yeron)|baj(a|an|ó)|retroced(e|en|ió)|se hunde(n)?|desplom(a|an|ó)|derrumb(e|a|ó)", -1), (@"pérdida(s)?|peor de lo esperado|no alcanz(a|ó) las expectativas", -2),
            (@"rebaja(n)? (la )?(calificación|recomendación)|recorta(n)? (el )?precio objetivo", -2), (@"demanda judicial|juicio|multa|investigación|sanción|default|cesación de pagos|despidos|suspende", -1),
        });

        private static (Regex, int)[] Build((string P, int W)[] src) =>
            src.Select(x => (new Regex(@"\b(" + x.P + @")\b", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant), x.W)).ToArray();

        // ---- Temas ----
        private static readonly (string Tag, Regex Re)[] Topics =
        {
            ("Resultados", new Regex(@"\b(earnings|quarterly|quarter results|revenue|eps|guidance|results|resultados|balance trimestral|ganancias trimestrales|facturación)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Analistas", new Regex(@"\b(upgrade[sd]?|downgrade[sd]?|price target|rating|analysts?|outperform|underperform|precio objetivo|recomendación|calificación)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Dividendos y recompras", new Regex(@"\b(dividends?|buyback|repurchase|dividendos?|recompra)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Fusiones y compras", new Regex(@"\b(acqui(re|res|red|sition)|merger|takeover|stake|adquisición|adquiere|fusión|compra de)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Juicios y regulación", new Regex(@"\b(lawsuit|sue[sd]?|antitrust|regulators?|probe|investigation|fined?|ftc|doj|sec charges|demanda|juicio|multa|regulador|investigación)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Directivos", new Regex(@"\b(ceo|cfo|chief executive|resigns?|steps down|appoints?|named|renuncia|nombra|designa)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Productos e IA", new Regex(@"\b(launch(es|ed)?|unveil(s|ed)?|ai|chips?|model|product|lanza|presenta|inteligencia artificial)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
            ("Macro", new Regex(@"\b(fed|interest rates?|inflation|tariffs?|recession|treasury|tasas|inflación|aranceles|riesgo país|bcra|dólar|licitación)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        };

        // ---- Avisos 8-K ----
        private static readonly Dictionary<string, (string Texto, bool Atencion)> Items8K = new()
        {
            ["1.01"] = ("Firmó un acuerdo importante", false), ["1.02"] = ("Terminó un acuerdo importante", true), ["1.03"] = ("Quiebra o concurso", true),
            ["2.01"] = ("Compró o vendió activos importantes", false), ["2.02"] = ("Publicó resultados", false), ["2.03"] = ("Tomó deuda nueva", false),
            ["2.04"] = ("Se aceleró una deuda", true), ["2.05"] = ("Reestructuración o cierre de operaciones", true), ["2.06"] = ("Desvalorizó activos", true),
            ["3.01"] = ("Aviso de posible baja de cotización", true), ["3.02"] = ("Emitió acciones nuevas", false), ["3.03"] = ("Cambios en derechos de los accionistas", false),
            ["4.01"] = ("Cambió de auditor", true), ["4.02"] = ("Balances anteriores no confiables", true),
            ["5.01"] = ("Cambio de control", true), ["5.02"] = ("Cambio de directivos", false), ["5.03"] = ("Cambió los estatutos", false),
            ["5.07"] = ("Votación de accionistas", false), ["7.01"] = ("Comunicado al mercado", false), ["8.01"] = ("Otros hechos relevantes", false), ["9.01"] = ("Estados y anexos", false),
        };

        private static string FormText(string form) => form switch
        {
            "10-Q" => "Balance trimestral", "10-K" or "10-K/A" => "Balance anual", "20-F" or "40-F" => "Balance anual (emisor extranjero)",
            "6-K" => "Comunicado de emisor extranjero", _ => "Aviso de hecho relevante",
        };

        public static Result Analyze(IEnumerable<NewsService.Item> items, IEnumerable<SecEdgarClient.Filing>? filings, int max = 8)
        {
            var res = new Result();
            foreach (var n in items)
            {
                var h = new Headline { Title = n.Title, Source = n.Source, Url = n.Url, PublishedUtc = n.PublishedUtc };
                h.Score = Math.Clamp(Lexicon.Where(l => l.Re.IsMatch(n.Title)).Sum(l => l.W), -3, 3);
                h.Tags = Topics.Where(t => t.Re.IsMatch(n.Title)).Select(t => t.Tag).Take(2).ToList();
                res.Headlines.Add(h);
            }

            // Tono del activo: pesan más las noticias de los últimos días
            double W(DateTime d) { var age = (DateTime.UtcNow - d).TotalDays; return age <= 3 ? 1 : age <= 7 ? 0.6 : 0.3; }
            res.Positivas = res.Headlines.Count(h => h.Score > 0);
            res.Negativas = res.Headlines.Count(h => h.Score < 0);
            var pos = res.Headlines.Where(h => h.Score > 0).Sum(h => h.Score * W(h.PublishedUtc));
            var neg = -res.Headlines.Where(h => h.Score < 0).Sum(h => h.Score * W(h.PublishedUtc));
            (res.Tone, res.Label) =
                pos + neg < 1 ? ("neu", "Sin novedades fuertes") :
                pos >= 2 * neg ? ("pos", "Mayormente positivas") :
                neg >= 2 * pos ? ("neg", "Mayormente negativas") : ("mix", "Mixtas");

            res.Topics = res.Headlines.SelectMany(h => h.Tags).GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3).ToList();

            foreach (var f in filings ?? Enumerable.Empty<SecEdgarClient.Filing>())
            {
                var partes = f.Items.Where(i => i != "9.01").Select(i => Items8K.TryGetValue(i, out var t) ? t : ($"Ítem {i}", false)).ToList();
                res.Filings.Add(new FilingView
                {
                    Fecha = f.Fecha, Form = f.Form, Url = f.Url,
                    Texto = partes.Count > 0 ? string.Join("; ", partes.Select(p => p.Item1)) : FormText(f.Form),
                    Atencion = partes.Any(p => p.Item2),
                });
            }
            res.Filings = res.Filings.OrderByDescending(f => f.Fecha).Take(5).ToList();
            res.Atencion = res.Filings.Any(f => f.Atencion);

            // Resumen en una oración
            var total = res.Headlines.Count;
            var partesResumen = new List<string>();
            if (total == 0) partesResumen.Add("No encontramos noticias en los últimos 14 días");
            else
            {
                partesResumen.Add($"{total} {(total == 1 ? "noticia" : "noticias")} en 14 días: {res.Positivas} {(res.Positivas == 1 ? "positiva" : "positivas")} y {res.Negativas} {(res.Negativas == 1 ? "negativa" : "negativas")}");
            }
            var ultimoResultado = res.Filings.FirstOrDefault(f => f.Texto.Contains("resultados", StringComparison.OrdinalIgnoreCase) || f.Form is "10-Q" or "10-K");
            if (ultimoResultado != null)
            {
                var t = ultimoResultado.Texto.ToLowerInvariant();
                var frase = t.StartsWith("publicó") ? t : "presentó su " + t;
                partesResumen.Add($"{frase} ante la SEC el {ultimoResultado.Fecha.ToString("dd/MM", Ar)}");
            }
            res.Summary = string.Join("; ", partesResumen) + ".";
            res.Headlines = res.Headlines.OrderByDescending(h => h.PublishedUtc).Take(max).ToList();
            return res;
        }
    }
}
