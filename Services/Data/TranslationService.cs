using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>
    /// Traducción automática de titulares al castellano, sin clave: el traductor público de Google y,
    /// si falla, MyMemory. Cada título traducido se guarda 30 días, así solo se traduce lo nuevo.
    /// Si no se puede traducir, se devuelve el original.
    /// </summary>
    public class TranslationService
    {
        private readonly HttpClient _http;
        private readonly DataCache _cache;
        private readonly ILogger<TranslationService> _log;
        private static int _googleFallos;

        public TranslationService(HttpClient http, DataCache cache, ILogger<TranslationService> log)
        {
            _http = http; _cache = cache; _log = log;
        }

        /// <summary>Traduce del inglés al castellano. Devuelve original → traducción (o el original si falló).</summary>
        public async Task<Dictionary<string, string>> ToSpanishAsync(IEnumerable<string> textos)
        {
            var distintos = textos.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToList();
            var result = new Dictionary<string, string>();
            using var gate = new SemaphoreSlim(4);
            var tareas = distintos.Select(async t =>
            {
                await gate.WaitAsync();
                try { return (t, await OneAsync(t)); }
                finally { gate.Release(); }
            });
            foreach (var (orig, tr) in await Task.WhenAll(tareas)) result[orig] = tr ?? orig;
            return result;
        }

        private async Task<string?> OneAsync(string text)
        {
            var key = "tr_es_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).Substring(0, 20);
            var r = await _cache.GetOrCreateAsync(key, TimeSpan.FromDays(30), async () =>
            {
                var t = _googleFallos < 5 ? await GoogleAsync(text) : null;
                t ??= await MyMemoryAsync(text);
                return t == null ? null : new[] { t };
            });
            return r.Value?.FirstOrDefault();
        }

        private async Task<string?> GoogleAsync(string text)
        {
            try
            {
                var url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=es&dt=t&q=" + Uri.EscapeDataString(text);
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(url));
                var sb = new StringBuilder();
                foreach (var seg in doc.RootElement[0].EnumerateArray())
                    if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String) sb.Append(seg[0].GetString());
                var s = sb.ToString().Trim();
                if (s.Length == 0) return null;
                _googleFallos = 0;
                return s;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _googleFallos);
                _log.LogInformation("Traductor de Google no respondió: {Msg}", ex.Message);
                return null;
            }
        }

        private async Task<string?> MyMemoryAsync(string text)
        {
            try
            {
                var url = "https://api.mymemory.translated.net/get?langpair=en|es&q=" + Uri.EscapeDataString(text);
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(url));
                var root = doc.RootElement;
                if (root.TryGetProperty("responseStatus", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt32() != 200) return null;
                var s = root.GetProperty("responseData").GetProperty("translatedText").GetString();
                // MyMemory avisa en mayúsculas cuando se agota el cupo gratuito
                return string.IsNullOrWhiteSpace(s) || s.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) ? null : System.Net.WebUtility.HtmlDecode(s);
            }
            catch (Exception ex)
            {
                _log.LogInformation("MyMemory no respondió: {Msg}", ex.Message);
                return null;
            }
        }
    }
}
