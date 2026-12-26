using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Analysis;
using InvertirOnlineApp.Services.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>
    /// Noticias de cada activo del portafolio, con tono y temas detectados automáticamente,
    /// y los avisos oficiales ante la SEC para las empresas de EE.UU.
    /// </summary>
    public class NoticiasModel : PageModel
    {
        private readonly IolClient _iol;
        private readonly NewsService _news;
        private readonly SecEdgarClient _sec;
        private readonly TranslationService _tr;

        public NoticiasModel(IolClient iol, NewsService news, SecEdgarClient sec, TranslationService tr)
        {
            _iol = iol; _news = news; _sec = sec; _tr = tr;
        }

        public record Tenencia(string Symbol, string Name, string Kind, decimal Peso);
        public List<Tenencia> Tenencias { get; private set; } = new();
        public string? Error { get; private set; }

        /// <summary>Símbolo usado para la renta fija argentina (bonos, letras, ON), agrupada en un solo bloque.</summary>
        public const string RentaFija = "RENTA_FIJA_AR";

        public async Task OnGetAsync()
        {
            ViewData["Title"] = "Noticias";
            var activos = await LoadActivosAsync();
            if (activos == null) { Error = "No se pudo traer tu portafolio de IOL para saber qué noticias buscar."; return; }
            if (activos.Any(InvertirOnlineApp.Services.PortfolioCurrency.EsDolar))
            {
                decimal? mep = null;
                try { mep = (await HttpContext.RequestServices.GetRequiredService<MarketQuotesService>().GetAsync()).Mep; } catch { }
                InvertirOnlineApp.Services.PortfolioCurrency.Normalize(activos, mep);
            }
            var total = activos.Sum(a => a.valorizado);
            if (total <= 0) return;

            var rf = 0m;
            foreach (var a in activos.OrderByDescending(a => a.valorizado))
            {
                var asset = AssetCatalog.FromIol(a.titulo.simbolo, a.titulo.tipo);
                var peso = a.valorizado / total * 100;
                if (asset == null) { rf += peso; continue; }
                if (Tenencias.Any(t => t.Symbol == asset.Symbol)) continue;
                Tenencias.Add(new Tenencia(asset.Symbol, asset.Name, Kind(asset, a.titulo.tipo), peso));
            }
            if (rf > 0) Tenencias.Add(new Tenencia(RentaFija, "Bonos, letras y ON argentinas", "rf", rf));
        }

        private async Task<List<Activo>?> LoadActivosAsync()
        {
            if (HttpContext.Session.GetString("IsDemo") == "true")
            {
                var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
                var f = Path.Combine(env.ContentRootPath, "App_Data", "demo", "portafolio.json");
                return System.IO.File.Exists(f) ? JsonSerializer.Deserialize<List<Activo>>(await System.IO.File.ReadAllTextAsync(f)) : new();
            }
            var token = await _iol.GetAccessTokenAsync(HttpContext);
            if (string.IsNullOrEmpty(token)) return null;
            var p = await _iol.GetPortfolioAsync(token);
            return p?.activos;
        }

        private static string Kind(Asset a, string? tipo) =>
            a.IsCrypto ? "crypto" : a.IsEtf ? "etf" : (tipo ?? "").Contains("accion", StringComparison.OrdinalIgnoreCase) ? "ar" : "us";

        /// <summary>Qué buscar para cada activo (en inglés para EE.UU., en castellano para Argentina).</summary>
        private static (string Query, bool English, string? Yahoo) QueryFor(string symbol, string name, string kind)
        {
            var etf = symbol switch
            {
                "SPY" or "VOO" or "IVV" => "\"S&P 500\" stocks",
                "QQQ" => "\"Nasdaq 100\" OR \"Nasdaq\" stocks",
                "DIA" => "\"Dow Jones\" stocks",
                "GLD" or "IAU" => "gold price",
                "SLV" => "silver price",
                "IBIT" or "BITO" => "bitcoin price OR \"bitcoin ETF\"",
                "ETHA" => "ether price OR \"ethereum ETF\"",
                "XLE" => "\"energy stocks\" OR \"oil prices\"",
                "XLF" => "\"bank stocks\" OR \"financial stocks\"",
                "XLV" => "\"healthcare stocks\"",
                "EWZ" => "Brazil stocks Bovespa",
                "ARGT" => "Argentina stocks",
                _ => null,
            };
            return kind switch
            {
                "rf" => ("riesgo país OR \"bonos soberanos\" OR \"licitación del Tesoro\" OR LECAP", false, null),
                "ar" => ($"\"{name}\" acciones OR {symbol}", false, null),
                "etf" or "crypto" => (etf ?? $"\"{name}\" ETF", true, null),
                _ => ($"\"{name}\" (stock OR shares OR earnings)", true, symbol switch { "BRKB" => "BRK-B", _ => symbol }),
            };
        }

        public async Task<IActionResult> OnGetAssetAsync(string symbol, string? name, string? kind)
        {
            symbol = (symbol ?? "").ToUpperInvariant();
            kind ??= "us";
            name = string.IsNullOrWhiteSpace(name) ? symbol : name;
            var (q, en, yahoo) = QueryFor(symbol, name, kind);
            var newsTask = _news.SearchAsync(q, en, yahoo);
            Task<List<SecEdgarClient.Filing>>? filingsTask = null;
            // Avisos oficiales ante la SEC: empresas de EE.UU. y argentinas con ADR (YPF, Pampa...)
            var usTicker = kind == "us" ? AssetCatalog.Resolve(symbol).UsTicker ?? symbol : kind == "ar" ? AssetCatalog.Resolve(symbol).UsTicker : null;
            if (usTicker != null && symbol != RentaFija) filingsTask = _sec.GetRecentFilingsAsync(usTicker);
            List<NewsService.Item> news;
            try { news = await newsTask; } catch { news = new(); }
            List<SecEdgarClient.Filing>? filings = null;
            if (filingsTask != null) { try { filings = await filingsTask; } catch { } }

            var r = NewsAnalyzer.Analyze(news, filings);
            // Titulares en inglés: el tono se calcula con el original y se muestran traducidos
            var trad = new Dictionary<string, string>();
            if (en && r.Headlines.Count > 0)
            {
                try { trad = await _tr.ToSpanishAsync(r.Headlines.Select(h => h.Title)); } catch { }
            }
            string T(string t) => trad.TryGetValue(t, out var x) && !string.IsNullOrWhiteSpace(x) ? x : t;
            return new JsonResult(new
            {
                symbol, english = en, translated = trad.Count > 0,
                tone = r.Tone, label = r.Label, summary = r.Summary, topics = r.Topics, atencion = r.Atencion,
                positivas = r.Positivas, negativas = r.Negativas,
                items = r.Headlines.Select(h => new { title = T(h.Title), original = T(h.Title) != h.Title ? h.Title : null, h.Source, h.Url, date = h.PublishedUtc, tone = h.Tone, tags = h.Tags }),
                filings = r.Filings.Select(f => new { date = f.Fecha, f.Form, text = f.Texto, f.Atencion, f.Url }),
            });
        }
    }
}
