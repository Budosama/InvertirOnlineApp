using System.Globalization;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Análisis técnico para swing trading (operaciones de días a semanas) con velas diarias:
    /// tendencia (EMA 20/50/200), momento (RSI, MACD), volatilidad (ATR), rupturas y retrocesos.
    /// Propone una entrada, un stop y dos objetivos con su relación riesgo/beneficio.
    /// </summary>
    public static class SwingEngine
    {
        private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

        public class Report
        {
            public string Symbol { get; set; } = "";
            public string Name { get; set; } = "";
            public decimal Price { get; set; }
            public decimal? Chg1 { get; set; }
            public decimal? Chg7 { get; set; }
            public decimal? Chg30 { get; set; }
            public decimal? Chg90 { get; set; }
            public decimal? Ema20 { get; set; }
            public decimal? Ema50 { get; set; }
            public decimal? Ema200 { get; set; }
            public decimal? Rsi { get; set; }
            public decimal? MacdHist { get; set; }
            public decimal? Atr { get; set; }
            public decimal? AtrPct { get; set; }
            public decimal? VolRatio { get; set; }
            public decimal? VsBtc30 { get; set; }
            public decimal High20 { get; set; }
            public decimal Low20 { get; set; }
            public List<decimal> Supports { get; set; } = new();
            public List<decimal> Resistances { get; set; } = new();
            public string Trend { get; set; } = "Lateral";   // Alcista | Bajista | Lateral
            public string Setup { get; set; } = "";
            public string Signal { get; set; } = "";
            public string Tone { get; set; } = "neutral";    // good | ok | neutral | warn | bad
            public int Score { get; set; }
            public decimal? EntryLow { get; set; }
            public decimal? EntryHigh { get; set; }
            public decimal? Stop { get; set; }
            public decimal? Target1 { get; set; }
            public decimal? Target2 { get; set; }
            public decimal? RiskReward { get; set; }
            public decimal? RiskPct { get; set; }
            public List<string> Reasons { get; set; } = new();
            public string? Error { get; set; }
            public DateTime? LastCandle { get; set; }
        }

        private static decimal? Ret(IReadOnlyList<decimal> c, int n) => c.Count > n && c[^(n + 1)] > 0 ? (c[^1] / c[^(n + 1)] - 1) * 100 : null;

        public static Report Analyze(string symbol, string name, IReadOnlyList<Candle> x, IReadOnlyList<Candle>? btc = null)
        {
            var r = new Report { Symbol = symbol, Name = name };
            if (x.Count < 60) { r.Error = "No hay suficiente historia de precios para analizar."; return r; }
            var c = x.Select(k => k.Close).ToList();
            r.Price = c[^1];
            r.LastCandle = x[^1].Date;
            r.Chg1 = Ret(c, 1); r.Chg7 = Ret(c, 7); r.Chg30 = Ret(c, 30); r.Chg90 = Ret(c, 90);
            r.Ema20 = Indicators.Ema(c, 20).Last();
            r.Ema50 = Indicators.Ema(c, 50).Last();
            r.Ema200 = x.Count >= 200 ? Indicators.Ema(c, 200).Last() : null;
            var rsi = Indicators.Rsi(c, 14);
            r.Rsi = rsi.Last();
            var macd = Indicators.Macd(c);
            r.MacdHist = macd.Histogram.Last();
            r.Atr = Indicators.Atr(x, 14).Last();
            r.AtrPct = r.Atr / r.Price * 100;
            var vol20 = x.Skip(Math.Max(0, x.Count - 21)).Take(20).Average(k => k.Volume);
            r.VolRatio = vol20 > 0 ? x[^1].Volume / vol20 : null;
            var prev20 = x.Skip(Math.Max(0, x.Count - 21)).Take(20).ToList();   // 20 velas anteriores a la última
            r.High20 = prev20.Max(k => k.High);
            r.Low20 = prev20.Min(k => k.Low);
            (r.Supports, r.Resistances) = Indicators.Levels(x, 120, 4, 2.5m);
            if (btc is { Count: > 31 } && symbol != "BTC")
            {
                var b = btc.Select(k => k.Close).ToList();
                r.VsBtc30 = Ret(c, 30) - Ret(b, 30);
            }

            decimal P = r.Price, atr = r.Atr ?? P * 0.04m;
            var e20 = r.Ema20 ?? P; var e50 = r.Ema50 ?? P;
            var ema50Ago = Indicators.Ema(c, 50).Ago(10);
            bool e50Up = ema50Ago.HasValue && e50 > ema50Ago.Value;
            bool alcista = P > e50 && (r.Ema200 == null || e50 > r.Ema200) && e50Up;
            bool bajista = P < e50 && (r.Ema200 == null || e50 < r.Ema200) && !e50Up;
            r.Trend = alcista ? "Alcista" : bajista ? "Bajista" : "Lateral";
            var rsiV = r.Rsi ?? 50;
            var rsiPrev = rsi.Ago(3) ?? rsiV;
            var swingLow10 = x.Skip(Math.Max(0, x.Count - 10)).Min(k => k.Low);
            var R = r.Reasons;
            string F(decimal v) => v.ToString(v >= 100 ? "#,##0" : v >= 1 ? "#,##0.00" : "0.0000", Ar);

            // ---- Setups (en orden de prioridad) ----
            if (P > r.High20 && !bajista && (r.VolRatio ?? 1) >= 1.2m && rsiV < 80)
            {
                r.Setup = "Ruptura de máximos de 20 días";
                r.Signal = "Comprar en ruptura"; r.Tone = "good";
                r.EntryLow = r.High20; r.EntryHigh = P;
                r.Stop = r.High20 - 1.5m * atr;   // si vuelve debajo del nivel roto con margen, la ruptura falló
                R.Add($"Cerró por encima del máximo de las últimas 20 velas ({F(r.High20)}) con {r.VolRatio?.ToString("0.0", Ar)} veces el volumen promedio.");
                R.Add("Lo ideal es entrar en un retesteo de esa zona; si vuelve a caer debajo, la ruptura falló.");
            }
            else if (alcista && rsiV > 75 || P > e20 + 3 * atr)
            {
                r.Setup = "Precio estirado";
                r.Signal = "Esperar retroceso"; r.Tone = "warn";
                r.EntryLow = e20; r.EntryHigh = e20 + 0.5m * atr;
                r.Stop = Math.Min(e50, e20 - 1.5m * atr);
                R.Add($"Subió mucho en poco tiempo (RSI {rsiV.ToString("0", Ar)}{(P > e20 + 3 * atr ? ", lejos de la media de 20" : "")}): comprar acá deja el stop muy lejos.");
                R.Add($"La zona para entrar con mejor riesgo es cerca de la media de 20 días ({F(e20)}).");
            }
            else if (alcista && P <= e20 + atr && P >= e50 - 0.5m * atr && rsiV is >= 38 and <= 65)
            {
                r.Setup = "Retroceso en tendencia alcista";
                r.Signal = "Comprar en retroceso"; r.Tone = "good";
                r.EntryLow = Math.Max(e50, Math.Min(P, e20) - 0.3m * atr); r.EntryHigh = Math.Max(P, e20);
                r.Stop = Math.Min(swingLow10, e50) - 0.5m * atr;
                R.Add($"La tendencia es alcista (precio sobre la media de 50 días, que sube) y el precio volvió a la zona de la media de 20 ({F(e20)}).");
                R.Add($"RSI {rsiV.ToString("0", Ar)}: se enfrió sin romper la tendencia.");
            }
            else if (!alcista && rsiV < 32 && rsiV > rsiPrev)
            {
                r.Setup = "Sobreventa con rebote";
                r.Signal = "Rebote especulativo"; r.Tone = "ok";
                r.EntryLow = P - 0.3m * atr; r.EntryHigh = P;
                r.Stop = swingLow10 - 0.5m * atr;
                R.Add($"RSI {rsiV.ToString("0", Ar)} en sobreventa y empezando a subir: puede venir un rebote.");
                R.Add("Va contra la tendencia: posición chica y stop corto.");
            }
            else if (!alcista && P < r.Low20)
            {
                r.Setup = "Ruptura de mínimos de 20 días";
                r.Signal = "Evitar"; r.Tone = "bad";
                R.Add($"Perforó el mínimo de las últimas 20 velas ({F(r.Low20)}): los vendedores tienen el control.");
                R.Add("No es momento de comprar. Si la tenés, ese nivel suele funcionar como stop.");
            }
            else if (bajista)
            {
                r.Setup = "Tendencia bajista";
                r.Signal = "Evitar"; r.Tone = "bad";
                R.Add($"El precio está debajo de la media de 50 días, que viene bajando{(r.Ema200 != null ? " y está por debajo de la de 200" : "")}.");
                R.Add($"Esperá que recupere la media de 50 ({F(e50)}) antes de pensar en comprar.");
            }
            else
            {
                r.Setup = alcista ? "Tendencia alcista, sin punto de entrada claro" : "Sin tendencia definida";
                r.Signal = "Esperar"; r.Tone = "neutral";
                R.Add(alcista ? $"Tendencia alcista, pero el precio no está en una zona de entrada con buen riesgo. Un retroceso a la media de 20 ({F(e20)}) sería mejor punto." :
                    $"El precio se mueve entre {F(r.Low20)} y {F(r.High20)}: una ruptura de cualquiera de los dos extremos marcaría el próximo movimiento.");
            }

            // ---- Objetivos y riesgo ----
            if (r.Stop is decimal st0 && r.EntryHigh is decimal eh0 && r.EntryLow is decimal el0)
                r.Stop = Math.Max(st0, (el0 + eh0) / 2 - 2.5m * atr);   // stop a no más de 2,5 ATR: más lejos, el riesgo por operación se dispara
            if (r.Stop is decimal st && r.EntryHigh is decimal eh && r.EntryLow is decimal el)
            {
                var entry = (el + eh) / 2;
                var risk = entry - st;
                if (risk > 0)
                {
                    var res = r.Resistances.Where(v => v > entry + risk).OrderBy(v => v).ToList();
                    r.Target1 = res.FirstOrDefault(v => v <= entry + 2.5m * risk) is decimal rr && rr > 0 ? rr : entry + 1.5m * risk;
                    r.Target2 = Math.Max(entry + 3 * risk, res.Skip(1).FirstOrDefault());
                    r.RiskReward = (r.Target1 - entry) / risk;
                    r.RiskPct = risk / entry * 100;
                    if (r.RiskReward < 1.2m && r.Tone == "good")
                    {
                        r.Tone = "ok";
                        R.Add("Ojo: la primera resistencia está cerca, la relación riesgo/beneficio es baja.");
                    }
                }
                else { r.Stop = null; }
            }

            // ---- Contexto ----
            if (r.MacdHist is decimal mh) R.Add(mh > 0 ? "MACD por encima de su señal: el impulso acompaña." : "MACD por debajo de su señal: el impulso es débil.");
            if (r.AtrPct is decimal ap) R.Add($"Se mueve en promedio {ap.ToString("0.0", Ar)} % por día (ATR): {(ap > 6 ? "muy volátil, usá posiciones chicas" : ap > 3.5m ? "volatilidad típica de cripto" : "volatilidad baja para cripto")}.");
            if (r.VsBtc30 is decimal vb) R.Add(vb >= 0 ? $"En 30 días le ganó a bitcoin por {vb.ToString("0.0", Ar)} puntos." : $"En 30 días quedó {(-vb).ToString("0.0", Ar)} puntos detrás de bitcoin.");

            // ---- Puntaje 0–100 para ordenar ----
            double s = 0;
            s += r.Trend == "Alcista" ? 35 : r.Trend == "Lateral" ? 17 : 3;
            s += rsiV switch { >= 50 and <= 68 => 20, > 68 and <= 75 => 12, >= 40 and < 50 => 12, > 75 => 5, _ => 4 };
            s += (r.MacdHist ?? 0) > 0 ? 10 : 0;
            s += P > e20 ? 8 : 0;
            s += P > e50 ? 7 : 0;
            s += r.VsBtc30 is decimal v2 ? Math.Clamp(10 + (double)v2 / 2, 0, 20) : r.Trend == "Alcista" ? 15 : 8;
            r.Score = (int)Math.Round(Math.Clamp(s, 0, 100));
            return r;
        }
    }
}
